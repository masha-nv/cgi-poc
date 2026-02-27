using Amazon.CDK;
using Constructs;
using Amazon.CDK.AWS.EC2;
using Amazon.CDK.AWS.SecretsManager;
using Amazon.CDK.AWS.RDS;
using Amazon.CDK.AWS.SQS;
using Amazon.CDK.AWS.IAM;
using Amazon.CDK.AWS.ElasticLoadBalancingV2;
using Amazon.CDK.AWS.ElasticLoadBalancingV2.Targets;

namespace Infra
{

    public class InfraStack : Stack
    {
        private Vpc DevVpc { get; set; }
        private Vpc TestVpc { get; set; }
        private Queue CopyQueue { get; set; }
        private CfnVPCPeeringConnection VpcPeering { get; set; }

        private DatabaseInstance DevDB { get; set; }
        private DatabaseInstance TestDB { get; set; }

        private Role Ec2Role { get; set; }

        private SecurityGroup Ec2SecurityGroup { get; set; }
        private CfnInstanceProfile InstanceProfile { get; set; }
        private Instance_ Ec2Instance { get; set; }


        internal InfraStack(Construct scope, string id, IStackProps props = null) : base(scope, id, props)
        {
            DevVpc = CreateDevVpc();

            TestVpc = CreateTestVpc();

            VpcPeering = SetPeering(DevVpc, TestVpc);

            ConfigureVpcPeeringRoutes();

            DevDB = CreateDevDb();

            CopyQueue = CreateQueue();

            TestDB = CreateTestDb();
            // Allow inbound access from the Dev VPC CIDR block to the Test DB on Postgres port
            TestDB.Connections.SecurityGroups[0].AddIngressRule(
                Peer.Ipv4(DevVpc.VpcCidrBlock),

                Port.Tcp(5432)
            );

            Ec2Role = CreateEc2Role();
            Ec2Role.AddManagedPolicy(
                ManagedPolicy.FromAwsManagedPolicyName("AmazonSSMManagedInstanceCore")
            );
            Ec2Role.AddManagedPolicy(
                ManagedPolicy.FromAwsManagedPolicyName("AmazonSQSFullAccess")
            );

            AddRolePolicies();

            InstanceProfile = CreateInstanceProfile();

            Ec2SecurityGroup = CreateEc2SecurityGroup();

            Ec2Instance = CreateEc2Instance();

            // allow sqs access
            CopyQueue.GrantConsumeMessages(Ec2Role);

            AddGateWayVPCEndpointForS3();

            CreateALB();

        }

        private ApplicationLoadBalancer CreateALB()
        {
            var albSg = new SecurityGroup(this, "ApiAlbSecurityGroup", new SecurityGroupProps
            {
                Vpc = DevVpc,
                AllowAllOutbound = true
            });
            var alb = new ApplicationLoadBalancer(this, "ApiAlb", new ApplicationLoadBalancerProps
            {
                Vpc = DevVpc,
                InternetFacing = true,
                SecurityGroup = albSg
            });
            var listener = alb.AddListener("HttpListener", new BaseApplicationListenerProps
            {
                Port = 80
            });

            listener.AddTargets("ApiTargets", new AddApplicationTargetsProps
            {
                Port = 80,
                Targets = new[] { new InstanceTarget(Ec2Instance, 80) }
            });

            Ec2SecurityGroup.AddIngressRule(
               alb.Connections.SecurityGroups[0],
               Port.Tcp(80),
                "Allow ALB to reach EC2"
           );

            return alb;
        }
        private Instance_ CreateEc2Instance()
        {
            var instance = new Instance_(this, "ApiEc2Instance", new Amazon.CDK.AWS.EC2.InstanceProps
            {
                Vpc = DevVpc,
                InstanceType = Amazon.CDK.AWS.EC2.InstanceType.Of(InstanceClass.BURSTABLE3, InstanceSize.SMALL),
                MachineImage = MachineImage.LatestAmazonLinux2023(),
                Role = Ec2Role,
                SecurityGroup = Ec2SecurityGroup,
                VpcSubnets = new SubnetSelection { SubnetType = SubnetType.PRIVATE_WITH_EGRESS },
                // <<< Add this metadata config >>>
                HttpTokens = HttpTokens.OPTIONAL,
                HttpEndpoint = true
            });

            instance.UserData.AddCommands(
                "#!/bin/bash",
                "dnf update -y",
                "dnf install -y postgresql jq unzip libicu",

                // ------------------------------
                // Initialize both databases
                // ------------------------------
                "cd /tmp",
                "cat > init-db.sql << 'EOF'",
                System.IO.File.ReadAllText("../init-db.sql").Replace("\r\n", "\n"),
                "EOF",

                $"DEV_SECRET=$(aws secretsmanager get-secret-value --secret-id {DevDB.Secret!.SecretArn} --region $(curl -s http://169.254.169.254/latest/meta-data/placement/region) --query 'SecretString' --output text)",
                "DEV_USER=$(echo $DEV_SECRET | jq -r .username)",
                "DEV_PASS=$(echo $DEV_SECRET | jq -r .password)",
                $"DEV_HOST={DevDB.DbInstanceEndpointAddress}",

                $"TEST_SECRET=$(aws secretsmanager get-secret-value --secret-id {TestDB.Secret!.SecretArn} --region $(curl -s http://169.254.169.254/latest/meta-data/placement/region) --query 'SecretString' --output text)",
                "TEST_USER=$(echo $TEST_SECRET | jq -r .username)",
                "TEST_PASS=$(echo $TEST_SECRET | jq -r .password)",
                $"TEST_HOST={TestDB.DbInstanceEndpointAddress}",

                "PGPASSWORD=$DEV_PASS psql -h $DEV_HOST -U $DEV_USER -d postgres -f /tmp/init-db.sql",
                "PGPASSWORD=$TEST_PASS psql -h $TEST_HOST -U $TEST_USER -d postgres -f /tmp/init-db.sql",
                // ------------------------------
                // Deploy API from S3
                // ------------------------------
                "mkdir -p /opt/api",
                "aws s3 cp s3://my-deploy-bucket-cgi/api.zip /opt/api/api.zip",
                "unzip -o /opt/api/api.zip -d /opt/api",
                "chmod +x /opt/api/DataBridge.Api",

                // ------------------------------
                // Create systemd service
                // ------------------------------
                "cat <<EOF > /etc/systemd/system/databridge.service",
                "[Unit]",
                "Description=DataBridge API",
                "After=network.target",
                "",
                "[Service]",
                "WorkingDirectory=/opt/api",
                "ExecStart=/opt/api/DataBridge.Api",
                "Restart=always",
                "RestartSec=5",
                "User=root",
                "Environment=ASPNETCORE_URLS=http://0.0.0.0:80",
                "Environment=ASPNETCORE_ENVIRONMENT=Production",
                $"Environment=DEV_SECRET_ARN={DevDB.Secret!.SecretArn}",
                $"Environment=TEST_SECRET_ARN={TestDB.Secret!.SecretArn}",
                $"Environment=COPY_QUEUE_URL={CopyQueue.QueueUrl}",
                "",
                "[Install]",
                "WantedBy=multi-user.target",
                "EOF",

                "systemctl daemon-reload",
                "systemctl enable databridge",
                "systemctl start databridge"
            );

            return instance;
        }

        private void AddGateWayVPCEndpointForS3()
        {
            DevVpc.AddGatewayEndpoint("S3GatewayEndpoint", new GatewayVpcEndpointOptions
            {
                Service = GatewayVpcEndpointAwsService.S3
            });
        }

        private CfnInstanceProfile CreateInstanceProfile()
        {
            return new CfnInstanceProfile(this, "ApiInstanceProfile", new CfnInstanceProfileProps
            {
                Roles = new[] { Ec2Role.RoleName }
            });
        }

        private SecurityGroup CreateEc2SecurityGroup()
        {
            var gr = new SecurityGroup(this, "ApiEc2SG", new SecurityGroupProps
            {
                Vpc = DevVpc,
                AllowAllOutbound = true,
            });
            DevDB.Connections.AllowDefaultPortFrom(gr);
            TestDB.Connections.AllowDefaultPortFrom(gr);

            return gr;
        }

        private void AddRolePolicies()
        {
            Ec2Role.AddToPolicy(new PolicyStatement(new PolicyStatementProps
            {
                Actions = new[]
                {
                    "sqs:ReceiveMessage",
                    "sqs:DeleteMessage",
                    "sqs:GetQueueUrl",
                    "sqs:GetQueueAttributes",
                    "sqs:SendMessage",
                    "sqs:ListQueues"
                },
                Resources = new[] { CopyQueue.QueueArn }
            }));

            Ec2Role.AddToPolicy(new PolicyStatement(new PolicyStatementProps
            {
                Actions = new[]
                {
                    "secretsmanager:GetSecretValue"
                },
                Resources = new[]
                {
                   "*"
                }
            }));

            Ec2Role.AddToPolicy(new PolicyStatement(new PolicyStatementProps
            {
                Actions = new[]
                {
                    "ssm:UpdateInstanceInformation",
                    "ssmmessages:*",
                    "ec2messages:*"
                },
                Resources = new[] { "*" }
            }));

            Ec2Role.AddToPolicy(new PolicyStatement(new PolicyStatementProps
            {
                Actions = new[]
                {
                    "s3:ListBucket",
                    "s3:GetObject"
                },
                Resources = new[]
                {
                    "arn:aws:s3:::my-deploy-bucket-cgi",
                    "arn:aws:s3:::my-deploy-bucket-cgi/*"
                }
            }));
            Ec2Role.AddToPolicy(new PolicyStatement(new PolicyStatementProps
            {
                Actions = new[]
                {
                    "elasticloadbalancing:DescribeTargetHealth"
                },
                Resources = new[] { "*" }
            }));
        }

        private Role CreateEc2Role()
        {
            return new Role(this, "ApiEc2Role", new RoleProps
            {
                AssumedBy = new ServicePrincipal("ec2.amazonaws.com")
            });
        }

        private Queue CreateQueue()
        {
            return new Queue(this, "CopyTableQueue", new QueueProps
            {
                VisibilityTimeout = Duration.Seconds(300)
            });
        }

        private DatabaseInstance CreateTestDb()
        {
            var testDbSecret = new Amazon.CDK.AWS.SecretsManager.Secret(this, "TestDbSecret", new SecretProps
            {
                GenerateSecretString = new SecretStringGenerator
                {
                    SecretStringTemplate = "{\"username\": \"cgiuser\"}",
                    GenerateStringKey = "password",
                    ExcludeCharacters = "/@\""
                }
            });
            return new DatabaseInstance(this, "TestDb", new DatabaseInstanceProps
            {
                Engine = DatabaseInstanceEngine.Postgres(new PostgresInstanceEngineProps
                {
                    Version = PostgresEngineVersion.VER_14
                }),
                Vpc = TestVpc,
                Credentials = Credentials.FromSecret(testDbSecret),
                InstanceType = Amazon.CDK.AWS.EC2.InstanceType.Of(InstanceClass.BURSTABLE3, InstanceSize.MICRO),
                VpcSubnets = new SubnetSelection
                {
                    SubnetType = SubnetType.PRIVATE_ISOLATED
                },
                RemovalPolicy = RemovalPolicy.DESTROY
            });
        }


        private DatabaseInstance CreateDevDb()
        {
            var devDbSecret = new Amazon.CDK.AWS.SecretsManager.Secret(this, "DevDbSecret", new SecretProps
            {
                GenerateSecretString = new SecretStringGenerator
                {
                    SecretStringTemplate = "{\"username\": \"cgiuser\"}",
                    GenerateStringKey = "password",
                    ExcludeCharacters = "/@\""
                }
            });
            return new DatabaseInstance(this, "DevDb", new DatabaseInstanceProps
            {
                Engine = DatabaseInstanceEngine.Postgres(new PostgresInstanceEngineProps
                {
                    Version = PostgresEngineVersion.VER_14
                }),
                Vpc = DevVpc,
                Credentials = Credentials.FromSecret(devDbSecret),
                InstanceType = Amazon.CDK.AWS.EC2.InstanceType.Of(InstanceClass.BURSTABLE3, InstanceSize.MICRO),
                VpcSubnets = new SubnetSelection
                {
                    SubnetType = SubnetType.PRIVATE_ISOLATED
                },
                RemovalPolicy = RemovalPolicy.DESTROY

            });
        }

        private void ConfigureVpcPeeringRoutes()
        {
            foreach (var subnet in DevVpc.PrivateSubnets)
            {
                new CfnRoute(this, $"DevToTestRoute{subnet.Node.Id}", new CfnRouteProps
                {
                    RouteTableId = subnet.RouteTable.RouteTableId,
                    DestinationCidrBlock = TestVpc.VpcCidrBlock,
                    VpcPeeringConnectionId = VpcPeering.Ref
                });
            }

            foreach (var subnet in TestVpc.IsolatedSubnets)
            {
                new CfnRoute(this, $"TestToDevRoute{subnet.Node.Id}", new CfnRouteProps
                {
                    RouteTableId = subnet.RouteTable.RouteTableId,
                    DestinationCidrBlock = DevVpc.VpcCidrBlock,
                    VpcPeeringConnectionId = VpcPeering.Ref
                });
            }
        }

        private CfnVPCPeeringConnection SetPeering(Vpc devVpc, Vpc testVpc)
        {
            return new CfnVPCPeeringConnection(
                this,
                "DevTestPeer",
                new CfnVPCPeeringConnectionProps
                {
                    VpcId = devVpc.VpcId,
                    PeerVpcId = testVpc.VpcId
                });
        }

        private Vpc CreateTestVpc()
        {
            return new Vpc(this, "TestVPC", new VpcProps
            {
                IpAddresses = IpAddresses.Cidr("10.1.0.0/16"),
                MaxAzs = 2,
                SubnetConfiguration = [
                                new SubnetConfiguration {
                        Name = "TestPrivateSubnetA",
                        SubnetType = SubnetType.PRIVATE_ISOLATED,
                        CidrMask = 24
                    },
                    new SubnetConfiguration {
                        Name= "TestPrivateSubnetB",
                        SubnetType = SubnetType.PRIVATE_ISOLATED,
                        CidrMask = 24
                    }
                            ]
            });
        }

        private Vpc CreateDevVpc()
        {
            var vpc = new Vpc(this, "DevVPC", new VpcProps
            {
                IpAddresses = IpAddresses.Cidr("10.0.0.0/16"),
                MaxAzs = 2,
                SubnetConfiguration =
                [
                    new SubnetConfiguration
                    {
                        Name = "DevPublicSubnetA",
                        SubnetType = SubnetType.PUBLIC,
                        CidrMask = 24
                    },
                    new SubnetConfiguration
                    {
                        Name = "DevPrivateWithEgressSubnetA",
                        SubnetType = SubnetType.PRIVATE_WITH_EGRESS,
                        CidrMask = 24
                    },
                    new SubnetConfiguration
                    {
                        Name = "DevPrivateSubnetB",
                        SubnetType = SubnetType.PRIVATE_ISOLATED,
                        CidrMask = 24
                    }
                ]
            });

            vpc.AddInterfaceEndpoint("SsmEndpoint",
            new InterfaceVpcEndpointOptions
            {
                Service = InterfaceVpcEndpointAwsService.SSM
            });

            vpc.AddInterfaceEndpoint("Ec2MessagesEndpoint",
                new InterfaceVpcEndpointOptions
                {
                    Service = InterfaceVpcEndpointAwsService.EC2_MESSAGES
                });

            vpc.AddInterfaceEndpoint("SsmMessagesEndpoint",
            new InterfaceVpcEndpointOptions
            {
                Service = InterfaceVpcEndpointAwsService.SSM_MESSAGES
            });

            return vpc;
        }
    }
}
