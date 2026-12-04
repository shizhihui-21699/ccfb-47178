using System.Text.Json;
using RelaySetting.Engine;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    o.SerializerOptions.WriteIndented = false;
});

var app = builder.Build();

// 命令行自检模式：dotnet run -- --selftest
if (args.Contains("--selftest"))
{
    return SelfTest.Run();
}

app.UseDefaultFiles();
app.UseStaticFiles();

var jsonOpts = new JsonSerializerOptions(JsonSerializerDefaults.Web)
{
    PropertyNamingPolicy = JsonNamingPolicy.CamelCase
};

// 虚构示例网络（单一数据源在后端 SeedNetwork）
app.MapGet("/api/seed", () => Results.Json(SeedNetwork.Build(), jsonOpts));

// 整定计算：autoSet=true 时由引擎自动选择动作电流/TMS/曲线；false 时按前端录入定值校核
app.MapPost("/api/calculate", (CalcRequest req) =>
{
    var net = req.Network ?? SeedNetwork.Build();
    var result = SettingEngine.Calculate(net, req.AutoSet);
    return Results.Json(result, jsonOpts);
});

// 曲线常数（前端绘图可直接引用，公式与 CurveMath 一致）
app.MapGet("/api/curves", () => Results.Json(new
{
    intervalSeconds = 0.30,
    curves = Enum.GetValues<CurveKind>().Select(k => new
    {
        kind = k.ToString(),
        label = CurveMath.Constants(k).Label,
        a = CurveMath.Constants(k).A,
        alpha = CurveMath.Constants(k).Alpha
    })
}, jsonOpts));

app.MapFallbackToFile("index.html");

app.Run();
return 0;

/// <summary>计算请求体。</summary>
public class CalcRequest
{
    public Network? Network { get; set; }
    public bool AutoSet { get; set; } = true;
}
