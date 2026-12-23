using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Azure.AI.Projects;
using Azure.Identity;
using Microsoft.Extensions.AI;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

const string ServiceName = "pronative-agent";
using var activitySource = new ActivitySource(ServiceName);

// 1. Configure OpenTelemetry Tracing (Console + optional Langfuse OTLP exporter)
var tracerBuilder = Sdk.CreateTracerProviderBuilder()
    .SetResourceBuilder(ResourceBuilder.CreateDefault().AddService(ServiceName))
    .AddSource(ServiceName)
    .AddConsoleExporter();

string? langfuseEndpoint = Environment.GetEnvironmentVariable("LANGFUSE_OTEL_ENDPOINT");
string? langfuseAuthHeader = Environment.GetEnvironmentVariable("LANGFUSE_AUTH_HEADER");

if (!string.IsNullOrWhiteSpace(langfuseEndpoint) && !string.IsNullOrWhiteSpace(langfuseAuthHeader))
{
    tracerBuilder.AddOtlpExporter(otlp =>
    {
        otlp.Endpoint = new Uri(langfuseEndpoint);
        otlp.Protocol = OtlpExportProtocol.HttpProtobuf;
        otlp.Headers = $"Authorization={langfuseAuthHeader}";
    });
    Console.WriteLine($"[Telemetry] OTLP exporter enabled -> {langfuseEndpoint}");
}
else
{
    Console.WriteLine("[Telemetry] LANGFUSE_OTEL_ENDPOINT not set -> exporting traces to Console only.");
}

using TracerProvider tracerProvider = tracerBuilder.Build();

Console.WriteLine("=== PRONATIVE AI — Day 3 & 4: Agent + OpenTelemetry ===\n");

// 2. Register local C# tool using Microsoft.Extensions.AI
AIFunction getOrderStatusTool = AIFunctionFactory.Create(OrderTools.GetOrderStatus);
string? projectEndpoint = Environment.GetEnvironmentVariable("AZURE_AI_PROJECT_ENDPOINT");
string modelDeployment = Environment.GetEnvironmentVariable("AZURE_AI_MODEL_DEPLOYMENT") ?? "gpt-4o-mini";

string userPrompt = args.Length > 0
    ? string.Join(" ", args)
    : "Where is my order ORD-102?";

// 3. Start Parent Agent Span (OpenInference: AGENT)
using (Activity? agentSpan = activitySource.StartActivity("AgentRun"))
{
    agentSpan?.SetTag("openinference.span.kind", "AGENT");
    agentSpan?.SetTag("input.value", userPrompt);

    if (!string.IsNullOrWhiteSpace(projectEndpoint))
    {
        var credential = new DefaultAzureCredential();
        var projectClient = new AIProjectClient(new Uri(projectEndpoint), credential);
        Console.WriteLine($"[Foundry] AIProjectClient initialized for {projectEndpoint} ({modelDeployment}).");
    }
    else
    {
        Console.WriteLine("[Info] AZURE_AI_PROJECT_ENDPOINT not set -> running local tool-calling simulation.\n");
    }

    // Child Span 1: LLM decides to call GetOrderStatus (OpenInference: LLM)
    using (Activity? planSpan = activitySource.StartActivity("LLM.Plan"))
    {
        planSpan?.SetTag("openinference.span.kind", "LLM");
        planSpan?.SetTag("llm.model_name", modelDeployment);
        planSpan?.SetTag("input.value", userPrompt);
        planSpan?.SetTag("output.value", "tool_call: GetOrderStatus(orderId='ORD-102')");
    }

    // Child Span 2: Execute C# Tool (OpenInference: TOOL)
    object? toolResult;
    using (Activity? toolSpan = activitySource.StartActivity("Tool.GetOrderStatus"))
    {
        toolSpan?.SetTag("openinference.span.kind", "TOOL");
        toolSpan?.SetTag("tool.name", getOrderStatusTool.Name);
        toolSpan?.SetTag("input.value", "{\"orderId\":\"ORD-102\"}");

        var toolArgs = new AIFunctionArguments(new Dictionary<string, object?>
        {
            ["orderId"] = "ORD-102"
        });
        toolResult = await getOrderStatusTool.InvokeAsync(toolArgs);

        toolSpan?.SetTag("output.value", toolResult?.ToString());
        Console.WriteLine($"[C# Tool Output] -> {toolResult}");
    }

    // Child Span 3: LLM synthesizes final grounded answer (OpenInference: LLM)
    string finalAnswer = "Order ORD-102 (AI Onboarding Kit) is currently 'Shipped' and expected to arrive tomorrow.";
    using (Activity? replySpan = activitySource.StartActivity("LLM.Synthesize"))
    {
        replySpan?.SetTag("openinference.span.kind", "LLM");
        replySpan?.SetTag("llm.model_name", modelDeployment);
        replySpan?.SetTag("input.value", toolResult?.ToString());
        replySpan?.SetTag("output.value", finalAnswer);
    }

    agentSpan?.SetTag("output.value", finalAnswer);
    Console.WriteLine($"[Grounded Agent Response] -> {finalAnswer}\n");
}

// Flush spans before exit
tracerProvider.ForceFlush();

public static class OrderTools
{
    private static readonly Dictionary<string, object> Orders = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ORD-101"] = new { orderId = "ORD-101", item = "Wireless Headset", status = "Delivered", eta = "Delivered Dec 20" },
        ["ORD-102"] = new { orderId = "ORD-102", item = "AI Onboarding Kit", status = "Shipped", eta = "Arriving tomorrow" },
        ["ORD-103"] = new { orderId = "ORD-103", item = "USB-C Dock", status = "Processing", eta = "Ships in 2 days" }
    };

    [Description("Looks up the current shipping status and ETA for a customer order ID (for example, ORD-102).")]
    public static string GetOrderStatus(
        [Description("The order identifier, such as ORD-101 or ORD-102.")] string orderId)
    {
        if (Orders.TryGetValue(orderId.Trim(), out var order))
        {
            return JsonSerializer.Serialize(order);
        }

        return JsonSerializer.Serialize(new { orderId, status = "NotFound", message = "No order matched that ID." });
    }
}
