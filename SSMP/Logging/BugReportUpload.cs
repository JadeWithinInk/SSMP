using System;
using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SSMP.Logging;

internal static class BugReportUpload {
    private const string Endpoint = "https://ssmp.8.216.29.23.sslip.io/v1/reports";

    internal static async Task<(int Issue, string Pending)> Submit(string id, string description, string diagnostics,
        string? session, (string? Path, int Count) archive, CancellationToken token) {
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) {
            Timeout = TimeSpan.FromSeconds(90), MaxResponseContentBufferSize = 4096
        };
        using var content = Content(id, description, diagnostics, session, archive);
        using var response = await client.PostAsync(Endpoint, content, token).ConfigureAwait(false);
        if ((int) response.StatusCode == 429) return (-1, "");
        response.EnsureSuccessStatusCode();
        return Receipt((int) response.StatusCode, await response.Content.ReadAsStringAsync().ConfigureAwait(false));
    }

    internal static HttpContent Content(string id, string description, string diagnostics, string? session,
        (string? Path, int Count) archive) {
        var header = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new {
            id,
            description,
            diagnostics,
            session = archive.Count > 0 ? session ?? "" : "",
            logs = archive.Count
        }));
        if (header.Length > 16384) throw new InvalidDataException();
        return new ReportContent(header, archive.Path);
    }

    internal static (int Issue, string Pending) Receipt(int status, string json) {
        var result = JObject.Parse(json);
        if (status is 200 or 201 && result["issue"]?.Type == JTokenType.Integer && result.Value<int>("issue") > 0) {
            return (result.Value<int>("issue"), "");
        }
        if (status == 202 && result.Value<int?>("issue") == 0 && result.Value<string>("receipt") is { } receipt &&
            Regex.IsMatch(receipt, @"\A[a-f0-9]{16}\z")) return (0, receipt);
        throw new InvalidDataException();
    }

    private sealed class ReportContent : HttpContent {
        private readonly byte[] _header;
        private readonly FileStream? _file;

        internal ReportContent(byte[] header, string? path) {
            Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            _header = header;
            if (path != null) _file = File.OpenRead(path);
        }

        protected override bool TryComputeLength(out long length) {
            length = 4 + _header.Length + (_file?.Length ?? 0);
            return true;
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context) {
            var size = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(size, _header.Length);
            await stream.WriteAsync(size, 0, size.Length).ConfigureAwait(false);
            await stream.WriteAsync(_header, 0, _header.Length).ConfigureAwait(false);
            if (_file != null) {
                _file.Position = 0;
                await _file.CopyToAsync(stream).ConfigureAwait(false);
            }
        }

        protected override void Dispose(bool disposing) {
            if (disposing) _file?.Dispose();
            base.Dispose(disposing);
        }
    }
}
