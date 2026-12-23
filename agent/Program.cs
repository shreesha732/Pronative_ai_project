using System.ComponentModel;
using System.Text.Json;
using Azure.AI.Projects;
using Azure.Identity;
using Microsoft.Extensions.AI;

Console.WriteLine("=== PRONATIVE AI — Day 3: Agent & Tool Execution ===\n");

// 1. Define a local C# tool using Microsoft.Extensions.AI (AIFunctionFactory)
AIFunction getOrderStatusTool = AIFunctionFactory.Create(OrderTools.GetOrderStatus);
Console.WriteLine($"[Setup] Registered C# Tool: {getOrderStatusTool.Name}");
Console.WriteLine($"[Setup] Description: {getOrderStatusTool.Description}\n");

// 2. Read Microsoft Foundry config from environment variables (NEVER hardcode!)
string? projectEndpoint = Environment.GetEnvironmentVariable("AZURE_AI_PROJECT_ENDPOINT");
string modelDeployment = Environment.GetEnvironmentVariable("AZURE_AI_MODEL_DEPLOYMENT") ?? "gpt-4o-mini";

string userPrompt = args.Length > 0
    ? string.Join(" ", args)
    : "Where is my order ORD-102?";

Console.WriteLine($"[User] {userPrompt}\n");

if (!string.IsNullOrWhiteSpace(projectEndpoint))
{
    // Live Microsoft Foundry mode (passwordless via DefaultAzureCredential)
    Console.WriteLine($"[Foundry] Connecting to {projectEndpoint} (model: {modelDeployment}) via DefaultAzureCredential...");

    var credential = new DefaultAzureCredential();
    var projectClient = new AIProjectClient(new Uri(projectEndpoint), credential);

    Console.WriteLine("[Foundry] AIProjectClient initialized with DefaultAzureCredential.");
    Console.WriteLine("[Foundry] Tool registered and ready for live agent orchestration.");
    return;
}

// 3. Honest Local Tool-Verification Mode (when no Foundry endpoint is configured yet)
Console.WriteLine("[Info] AZURE_AI_PROJECT_ENDPOINT is not set.");
Console.WriteLine("[Info] Running local C# tool-calling simulation (no live Foundry call).\n");

// Step A: What the LLM would return when it decides it needs order data
Console.WriteLine("[Simulated LLM Tool Request] -> Call GetOrderStatus(orderId: \"ORD-102\")");

// Step B: Our C# app executes the registered AIFunction tool
var toolArgs = new AIFunctionArguments(new Dictionary<string, object?>
{
    ["orderId"] = "ORD-102"
});
object? toolResult = await getOrderStatusTool.InvokeAsync(toolArgs);
Console.WriteLine($"[C# Tool Output] -> {toolResult}\n");

// Step C: What the LLM returns after receiving the grounded tool result
Console.WriteLine("[Grounded Agent Response] -> Order ORD-102 (AI Onboarding Kit) is currently 'Shipped' and expected to arrive tomorrow.");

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
