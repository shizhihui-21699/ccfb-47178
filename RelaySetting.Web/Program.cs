using RelaySetting.Engine;

var builder = WebApplication.CreateBuilder(args);

// 单体内存计算，无需数据库；JSON 使用 camelCase（与前端 JS 一致）。
builder.Services.Configure<Microsoft.AspNetCore.Http.Json.JsonOptions>(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
    o.SerializerOptions.WriteIndented = false;
});

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

var calc = new CalculationService();

app.MapGet("/api/health", () => Results.Ok(new { ok = true, service = "relay-setting", time = DateTime.Now }));

/// <summary>获取虚构示例网络；scenario=conflict 返回配合冲突演示数据。</summary>
app.MapGet("/api/sample", (string? scenario) =>
    Results.Ok(SampleNetwork.Create(scenario)));

/// <summary>提交（可能被设计员编辑过的）网络模型，返回完整短路 + 整定 + 配合报告。</summary>
app.MapPost("/api/calculate", (Network network) =>
{
    if (network is null)
        return Results.BadRequest(new { error = "网络模型为空" });
    try
    {
        var report = calc.Run(network);
        return Results.Ok(report);
    }
    catch (Exception ex)
    {
        return Results.Json(new { error = "计算失败", detail = ex.Message, stack = ex.StackTrace },
            statusCode: StatusCodes.Status500InternalServerError);
    }
});

// 前端单页兜底（非 API 路径返回 index.html）
app.MapFallbackToFile("index.html");

app.Run("http://127.0.0.1:5180");
