using System;
using Amazon.SQS;
using Amazon.SQS.Model;
using Microsoft.Extensions.Hosting;

namespace DataBridge.Api.Services;

public class SqsWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IAmazonSQS _sqs;
    private readonly IConfiguration _config;

    public SqsWorker(IServiceScopeFactory scopeFactory, IAmazonSQS amazonSQS, IConfiguration configuration)
    {
        _scopeFactory = scopeFactory;
        _sqs = amazonSQS;
        _config = configuration;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var queueUrl = Environment.GetEnvironmentVariable("COPY_QUEUE_URL");
        while (!stoppingToken.IsCancellationRequested)
        {
            var response = await _sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = queueUrl,
                MaxNumberOfMessages = 5,
                WaitTimeSeconds = 10

            }, stoppingToken);

            if (response.Messages == null)
            {
                continue;
            }

            foreach (var message in response.Messages)
            {
                using var scope = _scopeFactory.CreateAsyncScope();
                var copyService = scope.ServiceProvider.GetRequiredService<ICopyService>();

                try
                {
                    await copyService.ProcessAsync(message.Body, stoppingToken);
                    await _sqs.DeleteMessageAsync(queueUrl, message.ReceiptHandle, stoppingToken);
                }
                catch (Exception ex)
                {
                    Console.WriteLine("Error processing message, {0}", ex.Message);
                    var d = new Dictionary<int, List<char>>();
                    var r = d.Values.SelectMany(l => l).ToArray();
                }
            }
        }
    }
}
