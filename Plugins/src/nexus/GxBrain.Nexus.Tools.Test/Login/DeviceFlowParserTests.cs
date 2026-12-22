using GxBrain.Nexus.Tools.Login;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Login
{
    [TestFixture]
    public class DeviceFlowParserTests
    {
        [Test]
        public void ParseDeviceCode_Ok()
        {
            string err;
            var info = DeviceFlowParser.ParseDeviceCode(Json.DeviceCodeOk, out err);
            Assert.That(err, Is.Null);
            Assert.That(info.DeviceCode, Is.EqualTo("dc123"));
            Assert.That(info.UserCode, Is.EqualTo("ABCD-1234"));
            Assert.That(info.VerificationUri, Is.EqualTo("https://github.com/login/device"));
            Assert.That(info.ExpiresInSeconds, Is.EqualTo(899));
            Assert.That(info.IntervalSeconds, Is.EqualTo(5));
        }

        [Test]
        public void ParseDeviceCode_ErrorFromGitHub()
        {
            string err;
            var info = DeviceFlowParser.ParseDeviceCode("{\"error\":\"device_flow_disabled\",\"error_description\":\"Device Flow must be explicitly enabled\"}", out err);
            Assert.That(info, Is.Null);
            Assert.That(err, Does.Contain("device_flow_disabled"));
        }

        [Test]
        public void ParseDeviceCode_GarbageBody()
        {
            string err;
            Assert.That(DeviceFlowParser.ParseDeviceCode("<html>", out err), Is.Null);
            Assert.That(err, Is.Not.Null);
        }

        [Test]
        public void ParsePoll_Pending() =>
            Assert.That(DeviceFlowParser.ParsePoll(Json.Pending).Kind, Is.EqualTo(DevicePollKind.Pending));

        [Test]
        public void ParsePoll_SlowDown_ConIntervalo()
        {
            var r = DeviceFlowParser.ParsePoll("{\"error\":\"slow_down\",\"interval\":10}");
            Assert.That(r.Kind, Is.EqualTo(DevicePollKind.SlowDown));
            Assert.That(r.NewIntervalSeconds, Is.EqualTo(10));
        }

        [Test]
        public void ParsePoll_Expired() =>
            Assert.That(DeviceFlowParser.ParsePoll("{\"error\":\"expired_token\"}").Kind, Is.EqualTo(DevicePollKind.Expired));

        [Test]
        public void ParsePoll_Denied() =>
            Assert.That(DeviceFlowParser.ParsePoll("{\"error\":\"access_denied\"}").Kind, Is.EqualTo(DevicePollKind.Denied));

        [Test]
        public void ParsePoll_Success()
        {
            var r = DeviceFlowParser.ParsePoll(Json.TokenOk);
            Assert.That(r.Kind, Is.EqualTo(DevicePollKind.Success));
            Assert.That(r.AccessToken, Is.EqualTo("gho_fake_token"));
        }

        [Test]
        public void ParsePoll_OtroError_EsError() =>
            Assert.That(DeviceFlowParser.ParsePoll("{\"error\":\"incorrect_client_credentials\"}").Kind, Is.EqualTo(DevicePollKind.Error));

        [Test]
        public void ParsePoll_BodyIlegible_EsError() =>
            Assert.That(DeviceFlowParser.ParsePoll("").Kind, Is.EqualTo(DevicePollKind.Error));
    }
}
