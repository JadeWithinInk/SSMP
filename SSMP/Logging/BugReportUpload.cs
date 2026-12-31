using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SSMP.Logging;

internal static class BugReportUpload {
    private const string Endpoint = "https://ssmp.8.216.29.23.sslip.io/v1";

    internal const int MaxEmailLength = 254;

    internal static bool ValidEmail(string email) {
        if (email.Length == 0) return true;
        if (email.Length > MaxEmailLength) return false;
        var at = email.IndexOf('@');
        if (at is < 1 or > 64) return false;
        var local = email[..at];
        if (local[0] == '.' || local[^1] == '.' || local.Contains("..") ||
            !Regex.IsMatch(local, @"\A[A-Za-z0-9.!#$%&'*+/=?^_`{|}~-]+\z")) return false;
        var domain = email[(at + 1)..];
        return Regex.IsMatch(domain, @"\A(?:[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?\.)+" +
            @"(?:[A-Za-z]{2,63}|[Xx][Nn]--[A-Za-z0-9-]{0,58}[A-Za-z0-9])\z");
    }

    private static HttpClient Client() => new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) {
        Timeout = TimeSpan.FromSeconds(90), MaxResponseContentBufferSize = 4096
    };

    internal static async Task<string?> UploadGist(HttpContent content, CancellationToken token) {
        using var client = Client();
        using var response = await client.PostAsync(Endpoint + "/gists", content, token).ConfigureAwait(false);
        if ((int) response.StatusCode == 429) return null;
        if ((int) response.StatusCode == 413) throw new InvalidDataException();
        if ((int) response.StatusCode is not (200 or 201)) throw new HttpRequestException();
        return GistId(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
    }

    internal static string GistId(string json) {
        var id = JObject.Parse(json)["id"];
        if (id?.Type != JTokenType.String || !Regex.IsMatch(id.ToString(), @"\A[0-9a-f]{32}\z"))
            throw new HttpRequestException();
        return id.ToString();
    }

    internal static async Task<(int Issue, string Pending, bool EmailDeclined)> Submit(string id, string description,
        string diagnostics, string? session, string? upload, string email, CancellationToken token) {
        using var client = Client();
        using var content = Content(id, description, diagnostics, session, upload, email);
        using var response = await client.PostAsync(Endpoint + "/reports", content, token).ConfigureAwait(false);
        if ((int) response.StatusCode == 429) return (-1, "", false);
        response.EnsureSuccessStatusCode();
        return Receipt((int) response.StatusCode, await response.Content.ReadAsStringAsync().ConfigureAwait(false));
    }

    internal static HttpContent Content(string id, string description, string diagnostics, string? session,
        string? upload, string email) {
        if (!ValidEmail(email) || upload != null && !Regex.IsMatch(upload, @"\A[0-9a-f]{32}\z"))
            throw new InvalidDataException();
        var metadata = JObject.FromObject(new {
            id,
            description,
            diagnostics,
            session = upload == null ? "" : session ?? "",
            upload = upload ?? ""
        });
        if (email.Length > 0) metadata["email"] = email;
        var json = metadata.ToString(Formatting.None);
        if (Encoding.UTF8.GetByteCount(json) > 16384) throw new InvalidDataException();
        return new StringContent(json, Encoding.UTF8, "application/json");
    }

    internal static (int Issue, string Pending, bool EmailDeclined) Receipt(int status, string json) {
        var result = JObject.Parse(json);
        var declined = result.Value<bool?>("email") == false;
        if (status is 200 or 201 && result["issue"]?.Type == JTokenType.Integer && result.Value<int>("issue") > 0) {
            return (result.Value<int>("issue"), "", declined);
        }
        if (status == 202 && result.Value<int?>("issue") == 0 && result.Value<string>("receipt") is { } receipt &&
            Regex.IsMatch(receipt, @"\A[a-f0-9]{16}\z")) return (0, receipt, declined);
        throw new InvalidDataException();
    }
}
