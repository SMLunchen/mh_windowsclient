using Google.Protobuf;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;
using Verb = Meshtastic.Protobufs.AdminMessage.PayloadVariantOneofCase;

namespace MeshhessenClient.Tests;

/// <summary>
/// The log used to hold every admin message as hex. Saving the node configuration therefore wrote the Wi-Fi
/// password, channel keys and the node's private key into meshhessen-client.log (seen 2026-12-16), a file
/// users attach to bug reports. Such writes are now logged by verb and size only, unless the user switches
/// on the debug setting "write keys and passwords to the log".
/// </summary>
public class AdminLogRedactionTests
{
    private const string WifiPassword = "correct-horse-battery";
    private static string Hex(string text) => Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(text)).ToLowerInvariant();

    private static AdminMessage NetworkWrite() => new()
    {
        SetConfig = new Config { Network = new Config.Types.NetworkConfig { WifiEnabled = true, WifiSsid = "HomeNet", WifiPsk = WifiPassword } },
    };

    [Fact]
    public void A_configuration_write_is_logged_without_its_bytes()
    {
        string line = MeshtasticProtocolService.AdminPayloadForLog(NetworkWrite(), includeSecrets: false);

        Assert.DoesNotContain(Hex(WifiPassword), line);
        Assert.DoesNotContain(Hex("HomeNet"), line);
        Assert.StartsWith($"payload[{NetworkWrite().CalculateSize()}]=<not logged", line);
    }

    [Fact]
    public void Channel_keys_private_keys_passwords_and_security_numbers_stay_out()
    {
        var key = ByteString.CopyFrom(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());
        string keyHex = Convert.ToHexString(key.ToByteArray()).ToLowerInvariant();
        var messages = new[]
        {
            new AdminMessage { SetChannel = new Channel { Index = 1, Settings = new ChannelSettings { Name = "Privat", Psk = key } } },
            new AdminMessage { SetConfig = new Config { Security = new Config.Types.SecurityConfig { PrivateKey = key } } },
            new AdminMessage { SetModuleConfig = new ModuleConfig { Mqtt = new ModuleConfig.Types.MQTTConfig { Password = WifiPassword } } },
            new AdminMessage { KeyVerification = new KeyVerificationAdmin { SecurityNumber = 852303, Nonce = 7 } },
            // what the device answers when the client reads the configuration
            new AdminMessage { GetChannelResponse = new Channel { Index = 1, Settings = new ChannelSettings { Name = "Privat", Psk = key } } },
            new AdminMessage { GetConfigResponse = new Config { Security = new Config.Types.SecurityConfig { PrivateKey = key } } },
            new AdminMessage { GetConfigResponse = new Config { Network = new Config.Types.NetworkConfig { WifiPsk = WifiPassword } } },
            new AdminMessage { GetModuleConfigResponse = new ModuleConfig { Mqtt = new ModuleConfig.Types.MQTTConfig { Password = WifiPassword } } },
        };

        foreach (var message in messages)
        {
            string line = MeshtasticProtocolService.AdminPayloadForLog(message, includeSecrets: false);
            Assert.DoesNotContain(keyHex, line);
            Assert.DoesNotContain(Hex(WifiPassword), line);
            Assert.Contains("not logged", line);
        }
    }

    [Fact]
    public void Requests_and_harmless_verbs_keep_their_bytes_for_diagnosis()
    {
        var request = new AdminMessage { GetConfigRequest = AdminMessage.Types.ConfigType.LoraConfig };
        string line = MeshtasticProtocolService.AdminPayloadForLog(request, includeSecrets: false);

        Assert.Equal($"payload[{request.CalculateSize()}]={Convert.ToHexString(request.ToByteArray()).ToLowerInvariant()}", line);
        Assert.False(MeshtasticProtocolService.AdminVerbCarriesSecrets(Verb.GetConfigRequest));
        Assert.False(MeshtasticProtocolService.AdminVerbCarriesSecrets(Verb.BeginEditSettings));
        Assert.False(MeshtasticProtocolService.AdminVerbCarriesSecrets(Verb.CommitEditSettings));
        Assert.False(MeshtasticProtocolService.AdminVerbCarriesSecrets(Verb.SetFavoriteNode));
    }

    [Fact]
    public void With_the_debug_switch_the_user_gets_the_full_message()
    {
        string line = MeshtasticProtocolService.AdminPayloadForLog(NetworkWrite(), includeSecrets: true);
        Assert.Contains(Hex(WifiPassword), line);
    }
}
