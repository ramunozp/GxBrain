using System;
using System.Collections.Generic;
using System.Threading;
using GxBrain.Nexus.Tools.Login;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Login
{
    [TestFixture]
    public class DeviceFlowClientTests
    {
        private static DeviceCodeInfo Info(int expires = 899) =>
            new DeviceCodeInfo { DeviceCode = "dc123", UserCode = "ABCD-1234", VerificationUri = "https://github.com/login/device", ExpiresInSeconds = expires, IntervalSeconds = 5 };

        [Test]
        public void RequestCode_EnviaClientIdYScopeVacio()
        {
            var t = new FakeTransport();
            t.Enqueue(GitHubDeviceFlowClient.DeviceCodeUrl, 200, Json.DeviceCodeOk);
            var c = new GitHubDeviceFlowClient(t, "cid");
            string err;
            var info = c.RequestCode(out err);
            Assert.That(info.UserCode, Is.EqualTo("ABCD-1234"));
            Assert.That(t.Forms[0]["client_id"], Is.EqualTo("cid"));
            Assert.That(t.Forms[0]["scope"], Is.EqualTo(""));
        }

        [Test]
        public void RequestCode_SinConexion_DevuelveNullConMotivo()
        {
            var t = new FakeTransport { Offline = true };
            var c = new GitHubDeviceFlowClient(t, "cid");
            string err;
            Assert.That(c.RequestCode(out err), Is.Null);
            Assert.That(err, Is.Not.Null);
        }

        [Test]
        public void WaitForToken_PendingLuegoOk_RespetaIntervalo()
        {
            var t = new FakeTransport();
            t.Enqueue(GitHubDeviceFlowClient.AccessTokenUrl, 200, Json.Pending);
            t.Enqueue(GitHubDeviceFlowClient.AccessTokenUrl, 200, Json.Pending);
            t.Enqueue(GitHubDeviceFlowClient.AccessTokenUrl, 200, Json.TokenOk);
            var sleeps = new List<double>();
            var c = new GitHubDeviceFlowClient(t, "cid", sleep: (span, ct) => sleeps.Add(span.TotalSeconds));
            var r = c.WaitForToken(Info(), CancellationToken.None);
            Assert.That(r.Kind, Is.EqualTo(DevicePollKind.Success));
            Assert.That(sleeps, Is.EqualTo(new[] { 5d, 5d, 5d }));
            Assert.That(t.Forms[0]["grant_type"], Is.EqualTo("urn:ietf:params:oauth:grant-type:device_code"));
            Assert.That(t.Forms[0]["device_code"], Is.EqualTo("dc123"));
        }

        [Test]
        public void WaitForToken_SlowDown_SumaCincoSegundos()
        {
            var t = new FakeTransport();
            t.Enqueue(GitHubDeviceFlowClient.AccessTokenUrl, 200, "{\"error\":\"slow_down\"}");
            t.Enqueue(GitHubDeviceFlowClient.AccessTokenUrl, 200, Json.TokenOk);
            var sleeps = new List<double>();
            var c = new GitHubDeviceFlowClient(t, "cid", sleep: (span, ct) => sleeps.Add(span.TotalSeconds));
            c.WaitForToken(Info(), CancellationToken.None);
            Assert.That(sleeps, Is.EqualTo(new[] { 5d, 10d }));
        }

        [Test]
        public void WaitForToken_Denied_Termina()
        {
            var t = new FakeTransport();
            t.Enqueue(GitHubDeviceFlowClient.AccessTokenUrl, 200, "{\"error\":\"access_denied\"}");
            var c = new GitHubDeviceFlowClient(t, "cid", sleep: (s, ct) => { });
            Assert.That(c.WaitForToken(Info(), CancellationToken.None).Kind, Is.EqualTo(DevicePollKind.Denied));
        }

        [Test]
        public void WaitForToken_VencePorTiempo()
        {
            var t = new FakeTransport();
            for (int i = 0; i < 3; i++) t.Enqueue(GitHubDeviceFlowClient.AccessTokenUrl, 200, Json.Pending);
            var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var c = new GitHubDeviceFlowClient(t, "cid", utcNow: () => now, sleep: (s, ct) => now = now.Add(s));
            var r = c.WaitForToken(Info(expires: 12), CancellationToken.None);
            Assert.That(r.Kind, Is.EqualTo(DevicePollKind.Expired));
        }

        [Test]
        public void WaitForToken_CorteDeRed_SeguiraIntentando()
        {
            var t = new FakeTransport();
            int n = 0;
            var c = new GitHubDeviceFlowClient(t, "cid", sleep: (s, ct) =>
            {
                n++;
                if (n == 1) t.Offline = true;
                if (n == 2) { t.Offline = false; t.Enqueue(GitHubDeviceFlowClient.AccessTokenUrl, 200, Json.TokenOk); }
            });
            Assert.That(c.WaitForToken(Info(), CancellationToken.None).Kind, Is.EqualTo(DevicePollKind.Success));
        }

        [Test]
        public void WaitForToken_Cancelado()
        {
            var t = new FakeTransport();
            var cts = new CancellationTokenSource();
            var c = new GitHubDeviceFlowClient(t, "cid", sleep: (s, ct) => cts.Cancel());
            Assert.That(c.WaitForToken(Info(), cts.Token).Kind, Is.EqualTo(DevicePollKind.Cancelled));
        }
    }
}
