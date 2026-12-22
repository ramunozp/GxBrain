using System;
using System.Collections.Generic;
using GxBrain.Nexus.Tools.Login;

namespace GxBrain.Nexus.Tools.Test.Login
{
    /// <summary>Transporte HTTP falso: respuestas encoladas por URL; una respuesta nula = sin conexión.</summary>
    internal sealed class FakeTransport : IGitHubTransport
    {
        public readonly Dictionary<string, Queue<GitHubHttpResult>> Queues =
            new Dictionary<string, Queue<GitHubHttpResult>>();
        public readonly List<string> Calls = new List<string>();
        public readonly List<IDictionary<string, string>> Forms = new List<IDictionary<string, string>>();
        public bool Offline;

        public void Enqueue(string url, int status, string body)
        {
            if (!Queues.ContainsKey(url)) Queues[url] = new Queue<GitHubHttpResult>();
            Queues[url].Enqueue(new GitHubHttpResult { StatusCode = status, Body = body });
        }

        public GitHubHttpResult PostForm(string url, IDictionary<string, string> form)
        {
            Calls.Add("POST " + url);
            Forms.Add(form);
            return Next(url);
        }

        public GitHubHttpResult GetWithBearer(string url, string bearerToken)
        {
            Calls.Add("GET " + url);
            return Next(url);
        }

        private GitHubHttpResult Next(string url)
        {
            if (Offline) throw new GitHubNetworkException("sin conexión (prueba)", null);
            Queue<GitHubHttpResult> q;
            if (!Queues.TryGetValue(url, out q) || q.Count == 0)
                throw new InvalidOperationException("Sin respuesta encolada para " + url);
            return q.Dequeue();
        }
    }

    internal sealed class FakeStore : ILoginStore
    {
        public StoredLogin Saved;
        public int DeleteCount;
        public StoredLogin Load() => Saved;
        public void Save(StoredLogin login) { Saved = login; }
        public void Delete() { Saved = null; DeleteCount++; }
    }

    internal static class Json
    {
        public const string DeviceCodeOk =
            "{\"device_code\":\"dc123\",\"user_code\":\"ABCD-1234\",\"verification_uri\":\"https://github.com/login/device\",\"expires_in\":899,\"interval\":5}";
        public const string Pending = "{\"error\":\"authorization_pending\"}";
        public const string TokenOk = "{\"access_token\":\"gho_fake_token\",\"token_type\":\"bearer\",\"scope\":\"\"}";
        public const string UserOk =
            "{\"login\":\"octocat\",\"id\":583231,\"name\":\"The Octocat\",\"avatar_url\":\"https://avatars.githubusercontent.com/u/583231?v=4\"}";
    }
}
