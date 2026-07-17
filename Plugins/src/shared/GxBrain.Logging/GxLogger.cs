using System;
using NLog;

namespace GxBrain.Logging
{
    public class GxLogger
    {
        private readonly ILogger _inner;

        private GxLogger(ILogger inner)
        {
            _inner = inner;
        }

        public static GxLogger For(Type type)
        {
            return new GxLogger(LogManager.GetLogger(type.FullName));
        }

        public static GxLogger For<T>()
        {
            return For(typeof(T));
        }

        public void Debug(string message) => _inner.Debug(message);
        public void Info(string message) => _inner.Info(message);
        public void Warn(string message) => _inner.Warn(message);

        public void Error(string message, Exception ex = null)
        {
            if (ex != null)
                _inner.Error(ex, message);
            else
                _inner.Error(message);
        }

        public void Fatal(string message, Exception ex = null)
        {
            if (ex != null)
                _inner.Fatal(ex, message);
            else
                _inner.Fatal(message);
        }
    }
}
