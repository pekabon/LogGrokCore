using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace LogGrokCore.Data
{
    public class Loader : IDisposable
    {
        private readonly Task _loadingTask;
        private readonly CancellationTokenSource _cancellationTokenSource;
        private readonly ILineDataConsumer _lineProcessor;
        private readonly ILogger _logger;
        private readonly string _filePath;
        private bool _isDisposed;
        private const int BufferSize = 1024*1024;
        private static readonly TimeSpan DisposeTimeout = TimeSpan.FromSeconds(5);

        public Loader(
            LogFile logFile,
            ILineDataConsumer lineProcessor,
            ILogger logger,
            LogModelFacade logModelFacade)
        {
            var encoding = logFile.Encoding;
            var loaderImpl = new LoaderImpl(BufferSize, lineProcessor);
            _cancellationTokenSource = new CancellationTokenSource();
            _lineProcessor = lineProcessor;
            _logger = logger;
            _filePath = logFile.FilePath;
            
            Trace.TraceInformation($"Start loading {logFile.FilePath}.");
            var timeStamp = DateTime.Now;
            _loadingTask = Task.Factory.StartNew(
                () =>
                {
                    using var stream = logFile.OpenForSequentialRead();
                    SkipPreamble(stream, encoding);
                    loaderImpl.Load(stream,
                        encoding.GetBytes("\r"), encoding.GetBytes("\n"),
                        _cancellationTokenSource.Token);
                })
                .ContinueWith(t =>
                {
                    switch(t.Status)
                    {
                        case TaskStatus.RanToCompletion: 
                            Trace.TraceInformation($"Loaded {logFile.FilePath}, time spent: {DateTime.Now - timeStamp}.");
                            break; 
                        case TaskStatus.Canceled:
                            lineProcessor.Cancel();
                            logger.LogInformation($"Loading of {logFile.FilePath} was cancelled.");
                            break;
                        default: 
                            lineProcessor.Cancel();
                            logModelFacade.LoadException = t.Exception?.GetBaseException();
                            Trace.TraceError($"Unexpected loading result {t.Status} while loading {logFile.FilePath}.");
                            break;
                    }
                });
        }

        public bool IsLoading => !_loadingTask.IsCompleted;

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            _cancellationTokenSource.Cancel();
            _lineProcessor.Cancel();
            try
            {
                if (!_loadingTask.Wait(DisposeTimeout))
                {
                    _logger.LogWarning(
                        $"Loading of {_filePath} did not stop in {DisposeTimeout.TotalSeconds} seconds.");
                }
            }
            finally
            {
                if (_loadingTask.IsCompleted)
                {
                    _loadingTask.Dispose();
                }

                _cancellationTokenSource.Dispose();
            }
        }

        // The detector returns UTF8 also for a file without BOM.
        // Thus the stream skips the preamble only when the file starts with it.
        private static void SkipPreamble(Stream stream, Encoding encoding)
        {
            var preamble = encoding.Preamble;
            if (preamble.Length == 0)
            {
                return;
            }

            var buffer = new byte[preamble.Length];
            int length = 0, read;
            while (length < buffer.Length && (read = stream.Read(buffer, length, buffer.Length - length)) > 0)
                length += read;

            if (length == buffer.Length && buffer.AsSpan().StartsWith(preamble))
            {
                return;
            }

            stream.Seek(0, SeekOrigin.Begin);
        }
    }
}