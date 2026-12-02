using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using Microsoft.Win32.SafeHandles;
using Padm.Core.Models;
using Padm.Core.Utils;

namespace Padm.Core.Services;

public sealed class DownloadEngine : IDisposable
{
    private const string DefaultUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) " +
        "Chrome/131.0.0.0 Safari/537.36 PADM/1.0";

    private readonly AppSettings _settings;
    private readonly HttpClient _http;
    private readonly object _gate = new();
    private readonly List<DownloadItem> _queue = new();
    private readonly Dictionary<Guid, Session> _sessions = new();
    private readonly Timer _ticker;
    private int _maxConcurrent;
    private bool _disposed;

    public DownloadEngine(AppSettings settings)
    {
        _settings = settings;
        _maxConcurrent = Math.Clamp(settings.MaxConcurrent, 1, 8);

        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.None,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 10,
            ConnectTimeout = TimeSpan.FromSeconds(20),
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            MaxConnectionsPerServer = 64,
            EnableMultipleHttp2Connections = true
        };

        _http = new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", DefaultUserAgent);

        _ticker = new Timer(OnTick, null, TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(500));
    }

    public event EventHandler<DownloadItem>? StateChanged;
    public event EventHandler<DownloadItem>? Completed;
    public event EventHandler<DownloadItem>? Failed;
    public event EventHandler? ProgressTick;

    public int MaxConcurrent
    {
        get => _maxConcurrent;
        set
        {
            _maxConcurrent = Math.Clamp(value, 1, 8);
            Pump();
        }
    }

    public int ActiveSessionCount
    {
        get
        {
            lock (_gate)
            {
                return _sessions.Count;
            }
        }
    }

    public void Enqueue(DownloadItem item)
    {
        lock (_gate)
        {
            if (_sessions.ContainsKey(item.Id) || _queue.Any(q => q.Id == item.Id))
            {
                return;
            }

            item.Status = DownloadStatus.Queued;
            item.Error = null;
            item.SpeedBps = 0;
            item.EtaSeconds = 0;
            _queue.Add(item);
        }

        RaiseState(item);
        Pump();
    }

    public void Pause(DownloadItem item)
    {
        if (item.Status is DownloadStatus.Completed or DownloadStatus.Failed or
            DownloadStatus.Canceled or DownloadStatus.Paused)
        {
            return;
        }

        Session? session = null;
        lock (_gate)
        {
            _queue.RemoveAll(q => q.Id == item.Id);
            _sessions.TryGetValue(item.Id, out session);
        }

        if (session is not null)
        {
            session.RequestPause();
        }

        item.SpeedBps = 0;
        item.EtaSeconds = 0;
        item.Status = DownloadStatus.Paused;
        RaiseState(item);
    }

    public void Resume(DownloadItem item)
    {
        if (item.Status is not (DownloadStatus.Paused or DownloadStatus.Failed))
        {
            return;
        }

        item.Error = null;
        Enqueue(item);
    }

    public void Cancel(DownloadItem item, bool deleteTemporaryFile)
    {
        Session? session = null;
        lock (_gate)
        {
            _queue.RemoveAll(q => q.Id == item.Id);
            _sessions.TryGetValue(item.Id, out session);
        }

        if (session is not null)
        {
            session.RequestCancel(deleteTemporaryFile);
        }
        else if (deleteTemporaryFile)
        {
            DeleteTemp(item);
        }

        item.SpeedBps = 0;
        item.EtaSeconds = 0;
        item.Status = DownloadStatus.Canceled;
        RaiseState(item);
    }

    public void PauseAll()
    {
        List<DownloadItem> queued;
        List<Session> sessions;
        lock (_gate)
        {
            queued = _queue.ToList();
            _queue.Clear();
            sessions = _sessions.Values.ToList();
        }

        foreach (var item in queued)
        {
            item.Status = DownloadStatus.Paused;
            item.SpeedBps = 0;
            item.EtaSeconds = 0;
            RaiseState(item);
        }

        foreach (var session in sessions)
        {
            session.RequestPause();
            session.Item.Status = DownloadStatus.Paused;
            session.Item.SpeedBps = 0;
            session.Item.EtaSeconds = 0;
            RaiseState(session.Item);
        }
    }

    public void StartNow(DownloadItem item)
    {
        lock (_gate)
        {
            if (_sessions.ContainsKey(item.Id))
            {
                return;
            }

            var queued = _queue.FirstOrDefault(q => q.Id == item.Id);
            if (queued is not null)
            {
                var min = _queue.Count > 1 ? _queue.Min(q => q.SortOrder) : 0;
                queued.SortOrder = min - 1;
            }
        }

        if (item.Status == DownloadStatus.Paused)
        {
            Resume(item);
        }
        else if (item.Status == DownloadStatus.Queued)
        {
            Pump();
        }
    }

    public async Task ShutdownAsync()
    {
        List<Task> tasks;
        lock (_gate)
        {
            foreach (var session in _sessions.Values)
            {
                session.RequestPause();
                session.Item.Status = DownloadStatus.Paused;
            }

            foreach (var item in _queue)
            {
                item.Status = DownloadStatus.Paused;
            }

            _queue.Clear();
            tasks = _sessions.Values
                .Select(s => s.Task)
                .Where(t => t is not null)
                .Cast<Task>()
                .ToList();
        }

        if (tasks.Count == 0)
        {
            return;
        }

        try
        {
            await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(4)).ConfigureAwait(false);
        }
        catch
        {
            // Best effort: the app is closing.
        }
    }

    private void Pump()
    {
        if (_disposed)
        {
            return;
        }

        List<Session> started = new();
        lock (_gate)
        {
            while (_sessions.Count < _maxConcurrent && _queue.Count > 0)
            {
                var item = _queue
                    .OrderBy(q => q.SortOrder)
                    .ThenBy(q => q.CreatedAt)
                    .First();

                _queue.Remove(item);
                var session = new Session(item, GetSpeedLimit(item));
                _sessions[item.Id] = session;
                started.Add(session);
            }
        }

        foreach (var session in started)
        {
            session.Task = Task.Run(() => RunAsync(session));
        }
    }

    private long GetSpeedLimit(DownloadItem item) =>
        item.UseGlobalSpeedLimit ? _settings.GlobalSpeedLimitBytesPerSec : item.SpeedLimitBytesPerSec;

    private async Task RunAsync(Session session)
    {
        var item = session.Item;
        try
        {
            item.Status = DownloadStatus.Preparing;
            item.Error = null;
            RaiseState(item);

            var forceSingle = false;
            var restarted = false;

            while (true)
            {
                var ct = session.Token;
                ct.ThrowIfCancellationRequested();

                if (item.TotalBytes <= 0 || string.IsNullOrWhiteSpace(item.FileName) || item.Segments.Count == 0)
                {
                    await ProbeAsync(item, ct).ConfigureAwait(false);
                }

                try
                {
                    await RunCoreAsync(session, forceSingle, ct).ConfigureAwait(false);
                    return;
                }
                catch (OperationCanceledException) when (
                    session.RestartReason is not null &&
                    !session.PauseRequested &&
                    !session.CancelRequested)
                {
                    if (restarted)
                    {
                        throw session.RestartReason;
                    }

                    restarted = true;
                    forceSingle = session.RestartReason is RangeUnsupportedException;
                    session.RestartReason = null;
                    session.ReplaceCts();
                    ResetForRestart(session);
                    item.Status = DownloadStatus.Preparing;
                    RaiseState(item);
                }
                catch (RangeUnsupportedException) when (!restarted)
                {
                    restarted = true;
                    forceSingle = true;
                    session.RestartReason = null;
                    session.ReplaceCts();
                    ResetForRestart(session);
                    item.Status = DownloadStatus.Preparing;
                    RaiseState(item);
                }
                catch (RestartDownloadException) when (!restarted)
                {
                    restarted = true;
                    forceSingle = false;
                    session.RestartReason = null;
                    item.TotalBytes = 0;
                    item.Segments.Clear();
                    session.ReplaceCts();
                    ResetForRestart(session);
                    item.Status = DownloadStatus.Preparing;
                    RaiseState(item);
                }
            }
        }
        catch (OperationCanceledException)
        {
            item.SpeedBps = 0;
            item.EtaSeconds = 0;
            item.DownloadedBytes = item.Segments.Count > 0
                ? item.Segments.Sum(s => s.Downloaded)
                : session.Downloaded;

            if (session.CancelRequested)
            {
                item.Status = DownloadStatus.Canceled;
                if (session.DeleteTempOnStop)
                {
                    DeleteTemp(item);
                }
            }
            else
            {
                item.Status = DownloadStatus.Paused;
            }
        }
        catch (Exception ex)
        {
            item.Status = DownloadStatus.Failed;
            item.Error = string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message;
            item.SpeedBps = 0;
            item.EtaSeconds = 0;
            item.DownloadedBytes = item.Segments.Count > 0
                ? item.Segments.Sum(s => s.Downloaded)
                : session.Downloaded;
            Failed?.Invoke(this, item);
        }
        finally
        {
            if (item.Status is DownloadStatus.Preparing or DownloadStatus.Downloading)
            {
                item.Status = DownloadStatus.Paused;
            }

            lock (_gate)
            {
                if (_sessions.TryGetValue(item.Id, out var current) && ReferenceEquals(current, session))
                {
                    _sessions.Remove(item.Id);
                }
            }

            session.Dispose();
            RaiseState(item);
            Pump();
        }
    }

    private async Task RunCoreAsync(Session session, bool forceSingle, CancellationToken ct)
    {
        var item = session.Item;
        PreparePaths(item);

        if (item.TotalBytes > 0)
        {
            EnsureSegments(item, forceSingle);
            PrepareTempFile(item);
        }
        else
        {
            PrepareUnknownTempFile(item);
        }

        session.Downloaded = item.Segments.Sum(s => s.Downloaded);
        session.LastTickBytes = session.Downloaded;
        session.LastTickTime = DateTime.UtcNow;
        item.DownloadedBytes = session.Downloaded;
        item.Status = DownloadStatus.Downloading;
        RaiseState(item);

        var mode = item.TotalBytes > 0 ? FileMode.OpenOrCreate : FileMode.Create;
        using (var handle = File.OpenHandle(
                   item.TempPath,
                   mode,
                   FileAccess.Write,
                   FileShare.Read,
                   FileOptions.Asynchronous))
        {
            var tasks = item.Segments
                .Select(segment => Task.Run(() => DownloadSegmentAsync(session, segment, handle, ct), ct))
                .ToArray();

            try
            {
                await Task.WhenAll(tasks).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (session.RestartReason is not null)
            {
                throw session.RestartReason;
            }
        }

        ct.ThrowIfCancellationRequested();

        if (item.TotalBytes > 0)
        {
            if (item.Segments.Any(segment => !segment.IsComplete))
            {
                throw new IOException("The connection closed before the download completed.");
            }

            item.DownloadedBytes = item.TotalBytes;
        }
        else
        {
            item.TotalBytes = item.DownloadedBytes = session.Downloaded;
        }

        FinalizeItem(item);
    }

    private async Task DownloadSegmentAsync(
        Session session,
        DownloadSegment segment,
        SafeFileHandle handle,
        CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();

            if (segment.End >= 0 && segment.IsComplete)
            {
                return;
            }

            try
            {
                await DownloadSegmentOnceAsync(session, segment, handle, ct).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (RangeUnsupportedException)
            {
                throw;
            }
            catch (RestartDownloadException)
            {
                throw;
            }
            catch (Exception) when (attempt < 4 && !session.PauseRequested && !session.CancelRequested)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(600 * attempt), ct).ConfigureAwait(false);
            }
        }
    }

    private async Task DownloadSegmentOnceAsync(
        Session session,
        DownloadSegment segment,
        SafeFileHandle handle,
        CancellationToken ct)
    {
        var item = session.Item;
        var canRange = item.SupportsRanges && item.TotalBytes > 0 && segment.End >= 0;
        var useRange = canRange && (item.Segments.Count > 1 || segment.Start > 0 || segment.Downloaded > 0);

        if (!useRange && segment.Downloaded > 0)
        {
            if (item.Segments.Count > 1)
            {
                session.RestartReason = new RangeUnsupportedException();
                session.CancelCurrent();
                throw session.RestartReason;
            }

            Interlocked.Add(ref session.Downloaded, -segment.Downloaded);
            segment.Downloaded = 0;
        }

        var expectedOffset = segment.NextOffset;

        using var request = CreateRequest(item, HttpMethod.Get);
        if (useRange)
        {
            request.Headers.Range = new RangeHeaderValue(expectedOffset, segment.End);
            var validator = item.ETag ?? item.LastModified;
            if (segment.Downloaded > 0 && !string.IsNullOrWhiteSpace(validator))
            {
                request.Headers.TryAddWithoutValidation("If-Range", validator);
            }
        }

        using var response = await _http
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            if (segment.End >= 0 && segment.Downloaded >= segment.Length)
            {
                return;
            }

            throw new HttpRequestException("The server rejected the requested byte range.");
        }

        var partial = response.StatusCode == HttpStatusCode.PartialContent;

        if (response.StatusCode == HttpStatusCode.OK && useRange)
        {
            if (segment.Downloaded > 0 || item.Segments.Count > 1)
            {
                session.RestartReason = new RangeUnsupportedException();
                session.CancelCurrent();
                throw session.RestartReason;
            }
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"The server returned {(int)response.StatusCode} {response.ReasonPhrase}.");
        }

        long? remoteTotal = response.Content.Headers.ContentRange?.Length;
        if (!remoteTotal.HasValue && !partial)
        {
            remoteTotal = response.Content.Headers.ContentLength;
        }

        if (partial)
        {
            var range = response.Content.Headers.ContentRange;
            if (range?.From is long from && from != expectedOffset)
            {
                session.RestartReason = new RestartDownloadException();
                session.CancelCurrent();
                throw session.RestartReason;
            }

            if (remoteTotal is long total && item.TotalBytes > 0 && total != item.TotalBytes)
            {
                item.TotalBytes = total;
                session.RestartReason = new RestartDownloadException();
                session.CancelCurrent();
                throw session.RestartReason;
            }
        }

        if (item.TotalBytes <= 0 && remoteTotal is long knownTotal && knownTotal > 0)
        {
            item.TotalBytes = knownTotal;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var buffer = ArrayPool<byte>.Shared.Rent(128 * 1024);

        try
        {
            var offset = expectedOffset;
            var remaining = segment.End >= 0 ? segment.End - offset + 1 : long.MaxValue;

            while (remaining > 0)
            {
                var toRead = (int)Math.Min(buffer.Length, remaining);
                var read = await stream.ReadAsync(buffer.AsMemory(0, toRead), ct).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                await RandomAccess.WriteAsync(handle, buffer.AsMemory(0, read), offset, ct).ConfigureAwait(false);
                offset += read;
                remaining -= read;
                segment.Downloaded += read;
                Interlocked.Add(ref session.Downloaded, read);
                await session.Limiter.WaitAsync(read, ct).ConfigureAwait(false);
            }

            if (segment.End >= 0 && segment.Downloaded < segment.Length)
            {
                throw new IOException("The connection closed before the segment completed.");
            }

            if (segment.End < 0)
            {
                segment.End = segment.Start + segment.Downloaded - 1;
                item.TotalBytes = segment.Downloaded;
                item.DownloadedBytes = segment.Downloaded;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private async Task ProbeAsync(DownloadItem item, CancellationToken outerToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(outerToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var ct = timeout.Token;

        long? total = null;
        var ranges = false;
        string? fileName = null;
        string? etag = null;
        string? lastModified = null;
        string? mime = null;

        HttpResponseMessage? head = null;
        try
        {
            using var request = CreateRequest(item, HttpMethod.Head);
            head = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);

            if (head.IsSuccessStatusCode)
            {
                total = head.Content.Headers.ContentLength;
                ranges = head.Headers.AcceptRanges.Any(
                    value => value.Equals("bytes", StringComparison.OrdinalIgnoreCase));
                ApplyMetadata(head);
            }
        }
        catch (OperationCanceledException) when (!outerToken.IsCancellationRequested)
        {
            // Probe timeout: fall through to the ranged GET.
        }
        catch (HttpRequestException)
        {
            // Some servers reject HEAD; fall through.
        }
        finally
        {
            head?.Dispose();
        }

        if (total is null or <= 0 || !ranges)
        {
            using var request = CreateRequest(item, HttpMethod.Get);
            request.Headers.Range = new RangeHeaderValue(0, 0);
            using var response = await _http
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.PartialContent)
            {
                ranges = true;
                total = response.Content.Headers.ContentRange?.Length ?? total;
                ApplyMetadata(response);
            }
            else if (response.IsSuccessStatusCode)
            {
                ranges = false;
                total ??= response.Content.Headers.ContentLength;
                ApplyMetadata(response);
            }
            else if (total is null or <= 0)
            {
                throw new HttpRequestException(
                    $"The server returned {(int)response.StatusCode} {response.ReasonPhrase}.");
            }
        }

        item.TotalBytes = total is > 0 ? total.Value : 0;
        item.SupportsRanges = ranges && item.TotalBytes > 0;
        item.MimeType = mime ?? item.MimeType;

        if (string.IsNullOrWhiteSpace(item.FileName))
        {
            item.FileName = FileNameHelper.GetDefaultFileName(item.Url);
        }

        item.FileName = FileNameHelper.Sanitize(
            FileNameHelper.EnsureExtension(item.FileName, item.MimeType));

        item.Category = CategoryHelper.FromFileName(item.FileName);
        if (item.Category == DownloadCategory.Other && !string.IsNullOrWhiteSpace(item.MimeType))
        {
            item.Category = CategoryHelper.FromMime(item.MimeType);
        }

        RaiseState(item);

        void ApplyMetadata(HttpResponseMessage response)
        {
            var disposition = response.Content.Headers.ContentDisposition?.ToString();
            fileName ??= FileNameHelper.ParseContentDisposition(disposition);
            etag ??= response.Headers.ETag?.ToString();
            lastModified ??= response.Content.Headers.LastModified?.ToString("R");
            mime ??= response.Content.Headers.ContentType?.MediaType;

            if (total is null or <= 0)
            {
                total = response.Content.Headers.ContentLength;
            }

            if (fileName is not null && string.IsNullOrWhiteSpace(item.FileName))
            {
                item.FileName = fileName;
            }

            if (etag is not null)
            {
                item.ETag = etag;
            }

            if (lastModified is not null)
            {
                item.LastModified = lastModified;
            }
        }
    }

    private HttpRequestMessage CreateRequest(DownloadItem item, HttpMethod method)
    {
        var request = new HttpRequestMessage(method, item.Url);
        foreach (var (name, value) in item.Headers)
        {
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            request.Headers.TryAddWithoutValidation(name, value);
        }

        return request;
    }

    private void PreparePaths(DownloadItem item)
    {
        if (string.IsNullOrWhiteSpace(item.Folder))
        {
            item.Folder = _settings.DownloadFolder;
        }

        Directory.CreateDirectory(item.Folder);
        item.TempPath = AppPaths.PartialFile(item.Folder, item.Id);
        var partialFolder = Path.GetDirectoryName(item.TempPath);
        if (!string.IsNullOrEmpty(partialFolder))
        {
            Directory.CreateDirectory(partialFolder);
        }
    }

    private void EnsureSegments(DownloadItem item, bool forceSingle)
    {
        var total = item.TotalBytes;
        if (total <= 0)
        {
            item.Segments = new List<DownloadSegment>
            {
                new() { Index = 0, Start = 0, End = -1 }
            };
            return;
        }

        if (forceSingle || !item.SupportsRanges)
        {
            item.SupportsRanges = item.SupportsRanges && !forceSingle;
            if (item.Segments.Count != 1)
            {
                item.Segments.Clear();
            }
        }

        if (item.Segments.Count > 0 && !AreSegmentsValid(item.Segments, total))
        {
            item.Segments.Clear();
        }

        if (item.Segments.Count > 0)
        {
            return;
        }

        var threads = forceSingle || !item.SupportsRanges ? 1 : Math.Clamp(item.ThreadCount, 1, 16);
        if (threads > 1 && total < 1024 * 1024)
        {
            threads = 1;
        }

        threads = (int)Math.Min(threads, total);

        for (var i = 0; i < threads; i++)
        {
            var start = total * i / threads;
            var end = total * (i + 1) / threads - 1;
            item.Segments.Add(new DownloadSegment
            {
                Index = i,
                Start = start,
                End = end
            });
        }
    }

    private static bool AreSegmentsValid(List<DownloadSegment> segments, long total)
    {
        if (segments.Count == 0 || segments.Sum(s => s.Length) != total)
        {
            return false;
        }

        var ordered = segments.OrderBy(s => s.Start).ToList();
        if (ordered[0].Start != 0 || ordered[^1].End != total - 1)
        {
            return false;
        }

        for (var i = 1; i < ordered.Count; i++)
        {
            if (ordered[i].Start != ordered[i - 1].End + 1)
            {
                return false;
            }
        }

        return segments.All(s => s.Downloaded >= 0 && s.Downloaded <= s.Length);
    }

    private void PrepareTempFile(DownloadItem item)
    {
        var total = item.TotalBytes;
        var temp = item.TempPath;

        if (!File.Exists(temp))
        {
            if (item.Segments.Any(s => s.Downloaded > 0))
            {
                ResetSegmentProgress(item);
            }
        }
        else
        {
            var length = new FileInfo(temp).Length;
            if (length > total)
            {
                ResetSegmentProgress(item);
                TryDeleteFile(temp);
            }
        }

        using (var stream = new FileStream(temp, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read))
        {
            if (stream.Length != total)
            {
                stream.SetLength(total);
            }
        }
    }

    private void PrepareUnknownTempFile(DownloadItem item)
    {
        if (item.Segments.Count != 1 || item.Segments[0].End >= 0)
        {
            item.Segments = new List<DownloadSegment>
            {
                new() { Index = 0, Start = 0, End = -1 }
            };
            item.DownloadedBytes = 0;
        }

        if (item.Segments[0].Downloaded > 0)
        {
            ResetSegmentProgress(item);
        }

        TryDeleteFile(item.TempPath);
        using var stream = new FileStream(item.TempPath, FileMode.Create, FileAccess.Write, FileShare.Read);
    }

    private static void ResetSegmentProgress(DownloadItem item)
    {
        foreach (var segment in item.Segments)
        {
            segment.Downloaded = 0;
        }

        item.DownloadedBytes = 0;
    }

    private void ResetForRestart(Session session)
    {
        var item = session.Item;
        item.Segments.Clear();
        item.DownloadedBytes = 0;
        session.Downloaded = 0;
        session.LastTickBytes = 0;
        session.Speed = 0;
        TryDeleteFile(item.TempPath);
    }

    private void FinalizeItem(DownloadItem item)
    {
        var fileName = string.IsNullOrWhiteSpace(item.FileName)
            ? FileNameHelper.GetDefaultFileName(item.Url)
            : item.FileName;

        fileName = FileNameHelper.Sanitize(fileName);
        var target = FileNameHelper.GetUniquePath(item.Folder, fileName);

        if (!File.Exists(item.TempPath))
        {
            throw new FileNotFoundException("The partial download file is missing.", item.TempPath);
        }

        File.Move(item.TempPath, target);

        item.FilePath = target;
        item.FileName = Path.GetFileName(target);
        item.TotalBytes = Math.Max(item.TotalBytes, item.DownloadedBytes);
        item.DownloadedBytes = item.TotalBytes;
        item.Status = DownloadStatus.Completed;
        item.CompletedAt = DateTimeOffset.Now;
        item.SpeedBps = 0;
        item.EtaSeconds = 0;
        item.Error = null;

        TryDeleteEmptyPartialFolder(item.Folder);
        RaiseState(item);
        Completed?.Invoke(this, item);
    }

    private void OnTick(object? state)
    {
        List<Session> sessions;
        lock (_gate)
        {
            if (_sessions.Count == 0)
            {
                return;
            }

            sessions = _sessions.Values.ToList();
        }

        var now = DateTime.UtcNow;
        foreach (var session in sessions)
        {
            if (session.Item.Status is not (DownloadStatus.Preparing or DownloadStatus.Downloading))
            {
                continue;
            }

            var current = Interlocked.Read(ref session.Downloaded);
            var elapsed = Math.Max(0.001, (now - session.LastTickTime).TotalSeconds);
            var instant = Math.Max(0, (current - session.LastTickBytes) / elapsed);
            session.Speed = session.Speed <= 0 ? instant : session.Speed * 0.55 + instant * 0.45;
            session.LastTickBytes = current;
            session.LastTickTime = now;

            var item = session.Item;
            item.DownloadedBytes = current;
            item.SpeedBps = session.Speed;

            if (session.Speed > 1 && item.TotalBytes > current)
            {
                item.EtaSeconds = (long)((item.TotalBytes - current) / session.Speed);
            }
            else
            {
                item.EtaSeconds = 0;
            }
        }

        ProgressTick?.Invoke(this, EventArgs.Empty);
    }

    private void RaiseState(DownloadItem item) => StateChanged?.Invoke(this, item);

    private static void DeleteTemp(DownloadItem item)
    {
        TryDeleteFile(item.TempPath);
        TryDeleteEmptyPartialFolder(item.Folder);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // ignored
        }
    }

    private static void TryDeleteEmptyPartialFolder(string folder)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(folder))
            {
                return;
            }

            var partial = AppPaths.PartialFolder(folder);
            if (Directory.Exists(partial) &&
                !Directory.EnumerateFileSystemEntries(partial).Any())
            {
                Directory.Delete(partial);
            }
        }
        catch
        {
            // ignored
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _ticker.Dispose();
        _http.Dispose();
    }

    private sealed class Session : IDisposable
    {
        private readonly object _ctsGate = new();
        private CancellationTokenSource _cts = new();

        public Session(DownloadItem item, long speedLimit)
        {
            Item = item;
            Limiter = new TokenBucket(speedLimit);
            LastTickBytes = item.DownloadedBytes;
            LastTickTime = DateTime.UtcNow;
        }

        public DownloadItem Item { get; }
        public TokenBucket Limiter { get; }
        public Task? Task { get; set; }
        public long Downloaded;
        public long LastTickBytes;
        public DateTime LastTickTime;
        public double Speed;
        public volatile bool PauseRequested;
        public volatile bool CancelRequested;
        public volatile bool DeleteTempOnStop;
        public Exception? RestartReason;

        public CancellationToken Token
        {
            get
            {
                lock (_ctsGate)
                {
                    return _cts.Token;
                }
            }
        }

        public void RequestPause()
        {
            PauseRequested = true;
            CancelCurrent();
        }

        public void RequestCancel(bool deleteTemporaryFile)
        {
            CancelRequested = true;
            DeleteTempOnStop = deleteTemporaryFile;
            CancelCurrent();
        }

        public void CancelCurrent()
        {
            try
            {
                lock (_ctsGate)
                {
                    _cts.Cancel();
                }
            }
            catch
            {
                // ignored
            }
        }

        public void ReplaceCts()
        {
            lock (_ctsGate)
            {
                _cts = new CancellationTokenSource();
            }
        }

        public void Dispose()
        {
            try
            {
                _cts.Dispose();
            }
            catch
            {
                // ignored
            }
        }
    }

    private sealed class RangeUnsupportedException : Exception
    {
        public RangeUnsupportedException() : base("The server does not support resumable range requests.")
        {
        }
    }

    private sealed class RestartDownloadException : Exception
    {
        public RestartDownloadException() : base("The remote file changed while downloading.")
        {
        }
    }
}
