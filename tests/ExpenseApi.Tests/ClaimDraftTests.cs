using System.Net;
using ExpenseApi.DTOs;
using Xunit;

namespace ExpenseApi.Tests;

[Collection("api")]
public class ClaimDraftTests(TestApp app) : IntegrationTestBase(app)
{
    [Fact]
    public async Task CreateDraft_ComputesTotalsNormalizesInvoices_AndSupportsVersionedUpdate()
    {
        var employeeToken = await App.TokenAsync("employee");
        var categoryId = App.CategoryIdsByCode["TRAFFIC"];
        var today = DateTime.Now.ToString("yyyy-MM-dd");

        object Item(string invoiceNo) => new
        {
            invoiceNo,
            invoiceDate = today,
            categoryId,
            amount = 100m,
            taxRate = 0.13m,
            description = "税额精度测试"
        };

        var created = await App.PostAsync<ClaimDetailDto>("/api/claims/draft", employeeToken, new
        {
            title = "税额精度与发票规范化",
            categoryId,
            remark = "测试",
            items = new[] { Item(" inv-001 "), Item("INV-002"), Item("inv-003") }
        });

        Assert.Equal(HttpStatusCode.OK, created.Status);
        var draft = created.Data;
        Assert.Equal("Draft", draft.Status);
        Assert.Equal(1, draft.Version);
        Assert.Equal(300m, draft.TotalAmount);
        Assert.Equal(34.50m, draft.TotalTaxAmount); // 3 × round(100 - 100/1.13, 2) = 3 × 11.50
        Assert.Matches(@"^BX\d{8}\d{4}$", draft.ClaimNo);
        Assert.Equal(3, draft.Items.Count);
        Assert.All(draft.Items, i => Assert.Equal(11.50m, i.TaxAmount));
        Assert.Contains(draft.Items, i => i.InvoiceNo == "INV-001");
        Assert.DoesNotContain(draft.Items, i => i.InvoiceNo.Contains(' '));

        // 正常修改：全量替换明细并 Version+1
        var updated = await UpdateDraftAsync(employeeToken, draft.Id, 1, "修改后的标题", 200m, "INV-010", 0.09m);
        Assert.Equal(HttpStatusCode.OK, updated.Status);
        Assert.Equal(2, updated.Data.Version);
        Assert.Equal(200m, updated.Data.TotalAmount);
        Assert.Equal(16.51m, updated.Data.TotalTaxAmount);
        Assert.Single(updated.Data.Items);

        // 旧版本号修改：409
        var stale = await UpdateDraftAsync(employeeToken, draft.Id, 1, "旧版本修改", 100m, "INV-011");
        Assert.Equal(HttpStatusCode.Conflict, stale.Status);

        // 同一报销单内发票号重复：400
        var duplicate = await App.PutAsync<ClaimDetailDto>($"/api/claims/{draft.Id}", employeeToken, new
        {
            title = "同单重复发票",
            categoryId,
            remark = "测试",
            version = updated.Data.Version,
            items = new[] { Item("DUP-A"), Item("dup-a") }
        });
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.Status);
        Assert.Contains("重复", duplicate.Message);

        // 仅草稿可物理删除，删除后详情 404
        var deleted = await App.DeleteAsync<object>($"/api/claims/{draft.Id}", employeeToken);
        Assert.Equal(HttpStatusCode.OK, deleted.Status);
        var afterDelete = await App.GetAsync<ClaimDetailDto>($"/api/claims/{draft.Id}", employeeToken);
        Assert.Equal(HttpStatusCode.NotFound, afterDelete.Status);
    }

    [Fact]
    public async Task Draft_InvoiceDateAndDuplicateValidation_RejectsInvalidInput()
    {
        var employeeToken = await App.TokenAsync("employee");
        var categoryId = App.CategoryIdsByCode["TRAFFIC"];

        var future = await App.PostAsync<ClaimDetailDto>("/api/claims/draft", employeeToken, new
        {
            title = "未来日期发票",
            categoryId,
            remark = "",
            items = new[] { BuildItem("FUT-001", 100m, 0m, DateTime.Now.AddDays(1).ToString("yyyy-MM-dd")) }
        });
        Assert.Equal(HttpStatusCode.BadRequest, future.Status);
        Assert.Contains("开票日期", future.Message);

        var tooOld = await App.PostAsync<ClaimDetailDto>("/api/claims/draft", employeeToken, new
        {
            title = "过期发票",
            categoryId,
            remark = "",
            items = new[] { BuildItem("OLD-001", 100m, 0m, DateTime.Now.AddYears(-2).AddDays(-1).ToString("yyyy-MM-dd")) }
        });
        Assert.Equal(HttpStatusCode.BadRequest, tooOld.Status);
        Assert.Contains("2 年", tooOld.Message);

        var duplicateInClaim = await App.PostAsync<ClaimDetailDto>("/api/claims/draft", employeeToken, new
        {
            title = "同单重复发票",
            categoryId,
            remark = "",
            items = new[] { BuildItem("SAME-001", 100m), BuildItem(" same-001 ", 200m) }
        });
        Assert.Equal(HttpStatusCode.BadRequest, duplicateInClaim.Status);
        Assert.Contains("发票号码重复", duplicateInClaim.Message);

        // 纯空格标题不允许创建草稿
        var blankTitle = await App.PostAsync<ClaimDetailDto>("/api/claims/draft", employeeToken, new
        {
            title = "   ",
            categoryId,
            remark = "",
            items = new[] { BuildItem("BLANK-TITLE-001", 100m) }
        });
        Assert.Equal(HttpStatusCode.BadRequest, blankTitle.Status);
        Assert.Contains("标题", blankTitle.Message);
    }

    [Fact]
    public async Task TaxRate_IsRoundedToFourDecimals_BeforeTaxComputation()
    {
        var employeeToken = await App.TokenAsync("employee");
        var categoryId = App.CategoryIdsByCode["TRAFFIC"];

        var created = await App.PostAsync<ClaimDetailDto>("/api/claims/draft", employeeToken, new
        {
            title = "税率精度四舍五入",
            categoryId,
            remark = "",
            items = new[] { BuildItem("TAX-PRECISION-001", 100m, 0.12345m) }
        });

        Assert.Equal(HttpStatusCode.OK, created.Status);
        var item = Assert.Single(created.Data.Items);
        Assert.Equal(0.1235m, item.TaxRate); // 落库 DECIMAL(5,4) 精度
        Assert.Equal(10.99m, item.TaxAmount); // 按舍入后的 0.1235 计算：round(100 - 100/1.1235, 2)
        Assert.Equal(item.TaxAmount, created.Data.TotalTaxAmount);

        // 修改草稿走同一套校验与计算口径
        var updated = await UpdateDraftAsync(
            employeeToken, created.Data.Id, created.Data.Version, "税率精度四舍五入（改）", 100m, "TAX-PRECISION-001", 0.12345m);
        Assert.Equal(HttpStatusCode.OK, updated.Status);
        var updatedItem = Assert.Single(updated.Data.Items);
        Assert.Equal(0.1235m, updatedItem.TaxRate);
        Assert.Equal(10.99m, updatedItem.TaxAmount);
    }
}
