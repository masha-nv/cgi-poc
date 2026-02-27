1. S3
   Bucket private
   Used CloudFront OAC
   Bucket policy = CloudFront-generated policy
   Block Public Access = ON

2. CloudFront:
   Origins
   Origin #1 → S3 bucket (SPA)
   Origin #2 → ALB DNS (API)

Behaviors
Default behavior:
Path: _
Origin: S3
Cache policy: CachingDisabled (for POC)
API behavior:
Path: /api/_
Origin: ALB
Allowed methods: GET, POST, etc.
Cache policy: CachingDisabled

CloudFront routes:
/ and /assets/_ → S3
/api/_ → ALB → EC2 → .NET
Everything HTTPS from browser perspective.
