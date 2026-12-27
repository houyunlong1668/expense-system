using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ExpenseApi.Common;
using ExpenseApi.DTOs;
using Xunit;

namespace ExpenseApi.Tests;

[Collection("api")]
public class AttachmentTests(TestApp app) : IntegrationTestBase(app)
{
    [Fact]
    public async Task Attachment_UploadValidation_Permission_VersionAndDelete()
    {
        var employeeToken = await App.TokenAsync("employee");
        var otherToken = await App.TokenAsync("market_emp");

        var draft = await CreateDraftAsync(employeeToken, "附件安全测试", 100m, "ATT-001");
        var pdfBytes = Encoding.ASCII.GetBytes("%PDF-1.4\nfake pdf content for test\n");

        // 合法 PDF 上传：Version+1
        var uploaded = await UploadAsync(employeeToken, draft.Id, draft.Version, "invoice.pdf", pdfBytes, "application/pdf");
        Assert.Equal(HttpStatusCode.OK, uploaded.Status);
        var attachmentId = uploaded.Data.Id;

        var detail = await App.GetAsync<ClaimDetailDto>($"/api/claims/{draft.Id}", employeeToken);
        Assert.Equal(HttpStatusCode.OK, detail.Status);
        Assert.Equal(draft.Version + 1, detail.Data.Version);
        var attachment = Assert.Single(detail.Data.Attachments);
        Assert.Equal("invoice.pdf", attachment.OriginalFileName);

        // 伪装后缀（MZ 头 .pdf）被魔数校验拦截
        var fake = await UploadAsync(employeeToken, draft.Id, detail.Data.Version, "fake.pdf",
            Encoding.ASCII.GetBytes("MZ this is not a pdf"), "application/pdf");
        Assert.Equal(HttpStatusCode.BadRequest, fake.Status);
        Assert.Contains("文件内容", fake.Message);

        // 旧 Version 上传：409
        var pngBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        var stale = await UploadAsync(employeeToken, draft.Id, draft.Version, "logo.png", pngBytes, "image/png");
        Assert.Equal(HttpStatusCode.Conflict, stale.Status);

        // 非本人上传 → 403
        var otherUpload = await UploadAsync(otherToken, draft.Id, detail.Data.Version, "x.pdf", pdfBytes, "application/pdf");
        Assert.Equal(HttpStatusCode.Forbidden, otherUpload.Status);

        // 越权下载 → 403；本人下载内容一致
        using (var forbidden = await App.GetRawAsync($"/api/attachments/{attachmentId}/download", otherToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        using (var download = await App.GetRawAsync($"/api/attachments/{attachmentId}/download", employeeToken))
        {
            Assert.Equal(HttpStatusCode.OK, download.StatusCode);
            Assert.Equal(pdfBytes, await download.Content.ReadAsByteArrayAsync());
        }

        // 删除附件：Version+1，下载 404
        var deleted = await App.DeleteAsync<object>(
            $"/api/attachments/{attachmentId}?version={detail.Data.Version}", employeeToken);
        Assert.Equal(HttpStatusCode.OK, deleted.Status);

        var afterDelete = await App.GetAsync<ClaimDetailDto>($"/api/claims/{draft.Id}", employeeToken);
        Assert.Empty(afterDelete.Data.Attachments);
        Assert.Equal(detail.Data.Version + 1, afterDelete.Data.Version);

        using (var gone = await App.GetRawAsync($"/api/attachments/{attachmentId}/download", employeeToken))
        {
            Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        }
    }

    private async Task<ApiResponse<AttachmentInfoDto>> UploadAsync(
        string token, int claimId, int version, string fileName, byte[] bytes, string contentType)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "file", fileName);
        form.Add(new StringContent(version.ToString()), "version");

        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/claims/{claimId}/attachments") { Content = form };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var res = await App.Client.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        ApiResult<AttachmentInfoDto>? body = null;
        if (!string.IsNullOrWhiteSpace(text) && res.Content.Headers.ContentType?.MediaType == "application/json")
            body = JsonSerializer.Deserialize<ApiResult<AttachmentInfoDto>>(text, TestApp.JsonOptions);

        return new ApiResponse<AttachmentInfoDto>(res.StatusCode, body);
    }
}
