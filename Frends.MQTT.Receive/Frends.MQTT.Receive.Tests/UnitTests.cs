namespace Frends.MQTT.Receive.Tests;

using Frends.MQTT.Receive.Definitions;
using Frends.MQTT.Receive.Enums;
using Frends.MQTT.Receive.Helpers;
using MQTTnet;
using MQTTnet.Protocol;
using NUnit.Framework;
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Security;
using System.Security.Authentication;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Start broker with auto-generated TLS/auth:
/// docker-compose up -d
/// Run tests:
/// dotnet test
/// Clean up
/// docker-compose down --volumes
/// </summary>
[TestFixture]
internal class UnitTests
{
    private static Options options;
    private static string certPath;
    private static string keyPath;

    [OneTimeSetUp]
    public void OneTimeSetup()
    {
        var certDirectory = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "../../../output"));

        certPath = Path.Combine(certDirectory, "client.crt");
        keyPath = Path.Combine(certDirectory, "client.key");

        Assert.That(Directory.Exists(certDirectory), Is.True, $"Certificate directory not found: {certDirectory}");

        Assert.That(File.Exists(certPath), Is.True, $"Client certificate not found: {certPath}");

        Assert.That(File.Exists(keyPath), Is.True, $"Client key not found: {keyPath}");
    }

    [SetUp]
    public void Setup()
    {
        options = new Options
        {
            ErrorMessageOnFailure = string.Empty,
            ThrowErrorOnFailure = false,
            PayloadEncoding = PayloadEncoding.UTF8,
            EnableBom = false,
        };
    }

    [Test]
    public async Task Send_ShouldReturnErrorResult_WhenHostAddressIsInvalid()
    {
        var input = new Input
        {
            Host = "invalid_address",
            BrokerPort = 1883,
            Topic = "test/topic",
        };

        var result = await MQTT.Receive(input, options, CancellationToken.None);

        Assert.IsFalse(result.Success);
        Assert.That(result.Error.Message, Does.Contain("Error while connecting host"));
    }

    [Test]
    public async Task Send_ShouldReturnErrorResult_WhenBrokerPortIsInvalid()
    {
        var input = new Input
        {
            Host = "localhost",
            BrokerPort = 65535,
            Topic = "test/topic",
            UseTls12 = false,
        };

        var result = await MQTT.Receive(input, options, CancellationToken.None);

        Assert.IsFalse(result.Success);
        Assert.That(result.Error.Message, Does.Contain($"Error while trying to connect to MQTT broker: Error while connecting host"));
    }

    [Test]
    public async Task ShouldSuccessfullyConnectToBroker()
    {
        var input = new Input
        {
            Host = "localhost",
            BrokerPort = 1883,
            ClientId = Guid.NewGuid().ToString(),
            Topic = "example topic",
            ReceivingTime = 10,
            Username = "testuser",
            Password = "testpass",
            UseTls12 = false,
            QoS = QoS.ExactlyOnce,
            AllowInvalidCertificate = true,
        };

        var subscribeResult = await MQTT.Receive(input, options, default);
        Assert.That(
            subscribeResult.Success,
            Is.True,
            $"Subscribe failed. Error: {subscribeResult.Error?.Message}.");

        using var publisher = new MqttClientFactory().CreateMqttClient();
        await publisher.ConnectAsync(
            new MqttClientOptionsBuilder()
                .WithTcpServer(input.Host, input.BrokerPort)
                .WithCredentials(input.Username, input.Password)
                .Build());

        for (int i = 0; i < 6; i++)
        {
            await publisher.PublishAsync(
                new MqttApplicationMessageBuilder()
                    .WithTopic(input.Topic)
                    .WithPayload($"test message {i}")
                    .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.ExactlyOnce)
                    .Build());
        }

        var stopwatch = Stopwatch.StartNew();

        var result = await MQTT.Receive(input, options, default);

        stopwatch.Stop();

        Assert.That(result.Success, Is.True);

        Assert.That(
            stopwatch.Elapsed,
            Is.GreaterThanOrEqualTo(TimeSpan.FromSeconds(input.ReceivingTime)));

        Assert.That(
            stopwatch.Elapsed,
            Is.LessThan(TimeSpan.FromSeconds(input.ReceivingTime + 5)),
            "Task execution took longer than expected.");

        Assert.IsTrue(result.Success, "Receive");
        Assert.AreEqual(6, result.MessagesList.Count);
    }

    [Test]
    public async Task ShouldSuccessfullyConnectToBrokerWithTls()
    {
        var input = new Input
        {
            Host = "localhost",
            BrokerPort = 8883,
            ClientId = Guid.NewGuid().ToString(),
            Topic = "example topic",
            ReceivingTime = 10,
            Username = "testuser",
            Password = "testpass",
            UseTls12 = true,
            QoS = QoS.ExactlyOnce,
            AllowInvalidCertificate = true,
        };

        var subscribeResult = await MQTT.Receive(input, options, default);
        Assert.That(
            subscribeResult.Success,
            Is.True,
            $"Subscribe failed. Error: {subscribeResult.Error?.Message}.");

        using var publisher = new MqttClientFactory().CreateMqttClient();

        var tlsOptions = new MqttClientTlsOptions
        {
            UseTls = true,
            SslProtocol = SslProtocols.Tls12,
            CertificateValidationHandler = args =>
                args.SslPolicyErrors == SslPolicyErrors.None || input.AllowInvalidCertificate,
        };

        await publisher.ConnectAsync(
            new MqttClientOptionsBuilder()
                .WithTcpServer(input.Host, input.BrokerPort)
                .WithCredentials(input.Username, input.Password)
                .WithTlsOptions(tlsOptions)
                .Build());

        for (int i = 0; i < 6; i++)
        {
            await publisher.PublishAsync(
                new MqttApplicationMessageBuilder()
                    .WithTopic(input.Topic)
                    .WithPayload($"TLS test {i}")
                    .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.ExactlyOnce)
                    .Build());
        }

        var stopwatch = Stopwatch.StartNew();

        var result = await MQTT.Receive(input, options, default);

        stopwatch.Stop();

        Assert.That(result.Success, Is.True);

        Assert.That(
            stopwatch.Elapsed,
            Is.GreaterThanOrEqualTo(TimeSpan.FromSeconds(input.ReceivingTime)));

        Assert.That(
            stopwatch.Elapsed,
            Is.LessThan(TimeSpan.FromSeconds(input.ReceivingTime + 5)),
            "Task execution took longer than expected.");

        Assert.IsTrue(result.Success, "Receive");
        Assert.AreEqual(6, result.MessagesList.Count, "Missing messages. Check TLS handshake and broker logs.");
    }

    [Test]
    public async Task ShouldSuccessfullyConnectToBrokerWithTlsAndCertificate()
    {
        var input = new Input
        {
            Host = "localhost",
            BrokerPort = 8884,
            ClientId = Guid.NewGuid().ToString(),
            Topic = "example topic",
            ReceivingTime = 10,
            UseTls12 = true,
            QoS = QoS.ExactlyOnce,
            AllowInvalidCertificate = true,
            AuthenticationMethod = AuthenticationMethod.ClientCertificateFromFile,
            CertificateFilePath = certPath,
            CertificateKeyFilePath = keyPath,
        };

        var subscribeResult = await MQTT.Receive(input, options, default);

        Assert.That(
            subscribeResult.Success,
            Is.True,
            $"Subscribe failed. Error: {subscribeResult.Error?.Message}");

        using var publisher = new MqttClientFactory().CreateMqttClient();

        var tlsOptions = new MqttClientTlsOptionsBuilder()
            .WithCertificateValidationHandler(o =>
            {
                if (o.SslPolicyErrors != SslPolicyErrors.None)
                {
                    if (input.AllowInvalidCertificate)
                        return true;
                    else
                        throw new InvalidCredentialException(o.SslPolicyErrors.ToString());
                }

                return true;
            })
            .WithSslProtocols(SslProtocols.Tls12)
            .WithClientCertificates(new[] { CertificateLoader.LoadFromFile(certPath, keyPath) })
            .Build();

        await publisher.ConnectAsync(
            new MqttClientOptionsBuilder()
                .WithTcpServer(input.Host, input.BrokerPort)
                .WithTlsOptions(tlsOptions)
                .Build());

        for (int i = 0; i < 6; i++)
        {
            await publisher.PublishAsync(
                new MqttApplicationMessageBuilder()
                    .WithTopic(input.Topic)
                    .WithPayload($"TLS test {i}")
                    .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.ExactlyOnce)
                    .Build());
        }

        var stopwatch = Stopwatch.StartNew();

        var result = await MQTT.Receive(input, options, default);

        stopwatch.Stop();

        Assert.That(result.Success, Is.True);

        Assert.That(
            stopwatch.Elapsed,
            Is.GreaterThanOrEqualTo(TimeSpan.FromSeconds(input.ReceivingTime)));

        Assert.That(
            stopwatch.Elapsed,
            Is.LessThan(TimeSpan.FromSeconds(input.ReceivingTime + 5)),
            "Task execution took longer than expected.");

        Assert.IsTrue(result.Success, "Receive");
        Assert.AreEqual(6, result.MessagesList.Count, "Missing messages. Check TLS handshake and broker logs.");
    }

    [Test]
    public async Task ShouldOnlyReceiveLimitedAmountOfMessages()
    {
        var input = new Input
        {
            Host = "localhost",
            BrokerPort = 8884,
            ClientId = Guid.NewGuid().ToString(),
            Topic = "example topic",
            ReceivingTime = 10,
            MaxMessageCount = 3,
            UseTls12 = true,
            QoS = QoS.ExactlyOnce,
            AllowInvalidCertificate = true,
            AuthenticationMethod = AuthenticationMethod.ClientCertificateFromFile,
            CertificateFilePath = certPath,
            CertificateKeyFilePath = keyPath,
        };

        var subscribeResult = await MQTT.Receive(input, options, default);

        Assert.That(
            subscribeResult.Success,
            Is.True,
            $"Subscribe failed. Error: {subscribeResult.Error?.Message}");

        using var publisher = new MqttClientFactory().CreateMqttClient();

        var tlsOptions = new MqttClientTlsOptionsBuilder()
            .WithCertificateValidationHandler(o =>
            {
                if (o.SslPolicyErrors != SslPolicyErrors.None)
                {
                    if (input.AllowInvalidCertificate)
                        return true;
                    else
                        throw new InvalidCredentialException(o.SslPolicyErrors.ToString());
                }

                return true;
            })
            .WithSslProtocols(SslProtocols.Tls12)
            .WithClientCertificates(new[] { CertificateLoader.LoadFromFile(certPath, keyPath) })
            .Build();

        await publisher.ConnectAsync(
            new MqttClientOptionsBuilder()
                .WithTcpServer(input.Host, input.BrokerPort)
                .WithTlsOptions(tlsOptions)
                .Build());

        for (int i = 0; i < 6; i++)
        {
            await publisher.PublishAsync(
                new MqttApplicationMessageBuilder()
                    .WithTopic(input.Topic)
                    .WithPayload($"TLS test {i}")
                    .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.ExactlyOnce)
                    .Build());
        }

        var stopwatch = Stopwatch.StartNew();

        var result = await MQTT.Receive(input, options, default);

        stopwatch.Stop();

        Assert.That(result.Success, Is.True);

        Assert.That(
            stopwatch.Elapsed,
            Is.GreaterThanOrEqualTo(TimeSpan.FromSeconds(input.ReceivingTime)));

        Assert.That(
            stopwatch.Elapsed,
            Is.LessThan(TimeSpan.FromSeconds(input.ReceivingTime + 5)),
            "Task execution took longer than expected.");

        Assert.IsTrue(result.Success, "Receive");
        Assert.AreEqual(3, result.MessagesList.Count, "Missing messages. Check TLS handshake and broker logs.");
    }
}