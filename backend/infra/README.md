# Welcome to your CDK C# project!

This is a blank project for CDK development with C#.

The `cdk.json` file tells the CDK Toolkit how to execute your app.

It uses the [.NET CLI](https://docs.microsoft.com/dotnet/articles/core/) to compile and execute your project.

## Useful commands

- `dotnet build src` compile this app
- `cdk deploy` deploy this stack to your default AWS account/region
- `cdk diff` compare deployed stack with current state
- `cdk synth` emits the synthesized CloudFormation template

prompt
i am working on POC, and in that i use c#, .net, aws cdk. I need to build a webapp, so internal users can load data from test to dev dbs or prod to dev or any other combo, search for an item across any db. My app will be deployed in private vpc subnet in dev env in aws, test db can be in another vpc/subnet, prod in yet another. need to enable this communication in a safe way. I am focusing on test/dev for now for this POC. I have code written for iac in infra and api in databridge.api - review what i have thoroughly. and recommend next step towards completion of this poc (infra and api, i will do web app in react later, not a focus for this now)
