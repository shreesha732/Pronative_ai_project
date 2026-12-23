using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Azure.AI.OpenAI;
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

Console.WriteLine("=== PRONATIVE AI — Day 3 & 4: Live Foundry Agent + OpenTelemetry ===\n");

// 2. Wrap local C# tool with an OpenTelemetry child span
AIFunction getOrderStatusTool = AIFunctionFactory.Create(
    ([Description("The order identifier, such as ORD-101 or ORD-102.")] string orderId) =>
    {
        using Activity? toolSpan = activitySource.StartActivity("Tool.GetOrderStatus");
        toolSpan?.SetTag("openinference.span.kind", "TOOL");
        toolSpan?.SetTag("tool.name", "GetOrderStatus");
        toolSpan?.SetTag("input.value", orderId);

        string result = OrderTools.GetOrderStatus(orderId);
        toolSpan?.SetTag("output.value", result);
        Console.WriteLine($"[C# Tool Executed] GetOrderStatus(\"{orderId}\") -> {result}");
        return result;
    },
    name: "GetOrderStatus",
    description: "Looks up the current shipping status and ETA for a customer order ID (for example, ORD-102)."
);

string? projectEndpoint = Environment.GetEnvironmentVariable("AZURE_AI_PROJECT_ENDPOINT");
string modelDeployment = Environment.GetEnvironmentVariable("AZURE_AI_MODEL_DEPLOYMENT") ?? "gpt-4.1-mini";

string userPrompt = args.Length > 0
    ? string.Join(" ", args)
    : "Where is my order ORD-102? Please check its exact status.";

Console.WriteLine($"[User] {userPrompt}\n");

using (Activity? agentSpan = activitySource.StartActivity("AgentRun"))
{
    agentSpan?.SetTag("openinference.span.kind", "AGENT");
    agentSpan?.SetTag("input.value", userPrompt);

    if (!string.IsNullOrWhiteSpace(projectEndpoint))
    {
        // Live Microsoft Foundry mode (passwordless via DefaultAzureCredential)
        Console.WriteLine($"[Foundry] Connecting to {projectEndpoint} (deployment: {modelDeployment}) via DefaultAzureCredential...");

        var credential = new DefaultAzureCredential();
        IChatClient innerClient = new AzureOpenAIClient(new Uri(projectEndpoint), credential)
            .GetChatClient(modelDeployment)
            .AsIChatClient();

        IChatClient agentClient = new ChatClientBuilder(innerClient)
            .UseFunctionInvocation()
            .Build();

        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, "You are a helpful PRONATIVE order assistant. Always call GetOrderStatus when asked about an order ID."),
            new(ChatRole.User, userPrompt)
        };

        var options = new ChatOptions
        {
            Tools = [getOrderStatusTool]
        };

        using Activity? llmSpan = activitySource.StartActivity("LLM.FoundryChat");
        llmSpan?.SetTag("openinference.span.kind", "LLM");
        llmSpan?.SetTag("llm.model_name", modelDeployment);
        llmSpan?.SetTag("input.value", userPrompt);

        ChatResponse response = await agentClient.GetResponseAsync(messages, options);
        string replyText = response.Text ?? "(empty response)";

        llmSpan?.SetTag("output.value", replyText);
        agentSpan?.SetTag("output.value", replyText);

        Console.WriteLine($"\n[Live Foundry Agent Response] -> {replyText}\n");
    }
    else
    {
        Console.WriteLine("[Info] AZURE_AI_PROJECT_ENDPOINT not set -> running local tool-calling simulation.\n");

        var toolArgs = new AIFunctionArguments(new Dictionary<string, object?> { ["orderId"] = "ORD-102" });
        object? toolResult = await getOrderStatusTool.InvokeAsync(toolArgs);
        string fallbackAnswer = "Order ORD-102 (AI Onboarding Kit) is currently 'Shipped' and expected to arrive tomorrow.";

        agentSpan?.SetTag("output.value", fallbackAnswer);
        Console.WriteLine($"[Grounded Agent Response] -> {fallbackAnswer}\n");
    }
}

tracerProvider.ForceFlush();

public static class OrderTools
{
    private static readonly Dictionary<string, object> Orders = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ORD-101"] = new { orderId = "ORD-101", item = "Wireless Headset", status = "Delivered", eta = "Delivered Dec 20" },
        ["ORD-102"] = new { orderId = "ORD-102", item = "AI Onboarding Kit", status = "Shipped", eta = "Arriving tomorrow" },
        ["ORD-103"] = new { orderId = "ORD-103", item = "USB-C Dock", status = "Processing", eta = "Ships in 2 days" }
    };

    public static string GetOrderStatus(string orderId)
    {
        if (Orders.TryGetValue(orderId.Trim(), out var order))
        {
            return JsonSerializer.Serialize(order);
        }

        return JsonSerializer.Serialize(new { orderId, status = "NotFound", message = "No order matched that ID." });
    }
}
