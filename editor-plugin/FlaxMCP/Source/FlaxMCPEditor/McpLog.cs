using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using FlaxEngine;

namespace FlaxMCPEditor
{
    /// <summary>
    /// Log handler wrapper that captures engine logs into a ring buffer while forwarding to the original handler.
    /// </summary>
    public sealed class CaptureLogHandler : ILogHandler
    {
        private readonly ILogHandler _inner;

        /// <inheritdoc />
        public CaptureLogHandler(ILogHandler inner)
        {
            _inner = inner;
        }

        /// <inheritdoc />
        public event LogDelegate SendLog;

        /// <inheritdoc />
        public event LogExceptionDelegate SendExceptionLog;

        /// <inheritdoc />
        public void Log(LogType logType, FlaxEngine.Object context, string message)
        {
            McpLog.Add(logType, message);
            SendLog?.Invoke(logType, message, context, null);
            _inner?.Log(logType, context, message);
        }

        /// <inheritdoc />
        public void LogException(Exception exception, FlaxEngine.Object context)
        {
            McpLog.Add(LogType.Error, exception.ToString());
            SendExceptionLog?.Invoke(exception, context);
            _inner?.LogException(exception, context);
        }

        /// <inheritdoc />
        public void LogWrite(LogType logType, string message)
        {
            McpLog.Add(logType, message);
            SendLog?.Invoke(logType, message, null, null);
            _inner?.LogWrite(logType, message);
        }
    }

    /// <summary>
    /// Thread-safe ring buffer of recent engine log messages.
    /// </summary>
    public static class McpLog
    {
        /// <summary>
        /// A captured log entry.
        /// </summary>
        public struct Entry
        {
            /// <summary>UTC timestamp.</summary>
            public DateTime Time;
            /// <summary>Log level.</summary>
            public LogType Level;
            /// <summary>Message text.</summary>
            public string Message;
        }

        private const int Capacity = 2000;
        private static readonly ConcurrentQueue<Entry> Entries = new ConcurrentQueue<Entry>();

        /// <summary>
        /// Adds a log entry (called from any thread).
        /// </summary>
        public static void Add(LogType level, string message)
        {
            Entries.Enqueue(new Entry { Time = DateTime.UtcNow, Level = level, Message = message ?? string.Empty });
            while (Entries.Count > Capacity && Entries.TryDequeue(out _))
            {
            }
        }

        /// <summary>
        /// Gets the most recent entries, optionally filtered by level name (exact, case-insensitive).
        /// </summary>
        public static List<Entry> Get(int count, string level)
        {
            var all = Entries.ToArray();
            var result = new List<Entry>();
            for (int i = all.Length - 1; i >= 0 && result.Count < count; i--)
            {
                if (!string.IsNullOrEmpty(level) && !string.Equals(all[i].Level.ToString(), level, StringComparison.OrdinalIgnoreCase))
                    continue;
                result.Add(all[i]);
            }
            result.Reverse();
            return result;
        }
    }
}