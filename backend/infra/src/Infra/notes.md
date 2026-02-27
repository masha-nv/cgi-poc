to bootstrap to a new aws account run : cdk bootstrap aws://123456789012/us-east-1

connect to session manager in terminal run: aws ssm start-session --target i-010265ce73c580643

restart ec2 in ssm session:
sudo systemctl daemon-reload
sudo systemctl restart databridge
verify after restart:
sudo systemctl status databridge

check alb health:
aws elbv2 describe-target-health \
 --target-group-arn arn:aws:elasticloadbalancing:us-east-1:373313242934:targetgroup/InfraS-ApiAl-4MO8BEZJQIH7/dc109163a58f45e9 \
 --region us-east-1

check what port app is listening to in aws session
sudo ss -tulnp | grep DataBridge

check envs in ec2: cat /etc/systemd/system/databridge.service

connect to pgadmin in ec2 session manager:
psql \
-h infrastack-devdb10610b57-dz2wybavqe55.calcy0g86dl0.us-east-1.rds.amazonaws.com \
-U cgiuser \
-d postgres

check logs:
sudo journalctl -u databridge -n 50 --no-pager

#####################
to publish updatd dotnet api version:
from DataBridge.Api

1. rm -rf deploy
   dotnet publish DataBridge.Api.csproj \
    -c Release \
    -r linux-x64 \
    --self-contained true \
    -p:PublishSingleFile=true \
    -o deploy

2. cd deploy
   zip -r api.zip .
   aws s3 cp api.zip s3://my-deploy-bucket-cgi/api.zip
   cd ..
3. on ec2 (connect to session manager, see above):
   sudo rm -rf /opt/api
   sudo mkdir -p /opt/api
   sudo aws s3 cp s3://my-deploy-bucket-cgi/api.zip /opt/api/api.zip
   sudo unzip -o /opt/api/api.zip -d /opt/api
   cd /opt/api
   sudo chmod +x DataBridge.Api
   sudo ./DataBridge.Api

####################

VPC peering is a secure way to share resources across VPC boundaries, because traffic stays within the AWS network and does not traverse the public internet. per https://docs.aws.amazon.com/vpc/latest/peering/working-with-vpc-peering.html?utm_source=chatgpt.com

For scalability and resilience, I recommend decoupling the copy operation using SQS and a background worker service. This prevents API blocking, enables horizontal scaling, and allows safe retries for long-running data transfers.

currently when search is done, we do direct api from user to aws db.
for enterprise level solution , we can change and user workers in each env.
that way:

- API does NOT have DB credentials
- Each worker only accesses its own environment
- Strong isolation
- Highly scalable

User → API
↓
Fan-out to multiple queues
↓
Workers in each environment
↓
Each worker queries its own DB
↓
Results stored somewhere (Redis/S3/DB)
↓
API aggregates results

however the above improvement may not even be needed, unless data is massive

with the sync execution where user -> api -> db, this is still ssecure, since we have IAM role, secrets manager, security groups, vpc boundariers.
