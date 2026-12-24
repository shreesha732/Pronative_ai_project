using System.ComponentModel;
using System.Text.Json;
using Azure.AI.OpenAI;
using Azure.Identity;
using Azure.Search.Documents;
using Azure.Search.Documents.Models;
using Microsoft.Extensions.AI;

var builder = WebApplication.CreateBuilder(args);

// 1. Register CORS so the React frontend (localhost:5173) can call this API
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowLocalFrontend", policy =>
    {
        policy.WithOrigins("http://localhost:5173")
              .AllowAnyHeader()
              .AllowAnyMethod();
    });
});

// 2. Dependency Injection: use live Microsoft Foundry (+ optional Azure AI Search RAG)
//    when AZURE_AI_PROJECT_ENDPOINT is set, otherwise fall back to MockChatService.
string? foundryEndpoint = Environment.GetEnvironmentVariable("AZURE_AI_PROJECT_ENDPOINT");
if (!string.IsNullOrWhiteSpace(foundryEndpoint))
{
    string deployment = Environment.GetEnvironmentVariable("AZURE_AI_MODEL_DEPLOYMENT") ?? "gpt-4.1-mini";
    string? searchEndpoint = Environment.GetEnvironmentVariable("AZURE_SEARCH_ENDPOINT");
    string searchIndex = Environment.GetEnvironmentVariable("AZURE_SEARCH_INDEX") ?? "pronative-docs";

    builder.Services.AddSingleton<IChatService>(
        new FoundryChatService(foundryEndpoint, deployment, searchEndpoint, searchIndex));
}
else
{
    builder.Services.AddSingleton<IChatService, MockChatService>();
}

var app = builder.Build();
app.UseCors("AllowLocalFrontend");

// 3. Minimal API endpoints
app.MapGet("/health", (IChatService chatService) =>
{
    return Results.Ok(new
    {
        status = "ok",
        service = "pronative-backend",
        mode = chatService is FoundryChatService ? "foundry+rag" : "mock",
        timestampUtc = DateTime.UtcNow
    });
});

app.MapPost("/chat", async (ChatRequest request, IChatService chatService) =>
{
    if (string.IsNullOrWhiteSpace(request.Message))
    {
        return Results.BadRequest(new { error = "Message cannot be empty." });
    }

    var response = await chatService.GetReplyAsync(request.Message);
    return Results.Ok(response);
});

app.Run();

// 4. Request/Response DTOs
public record ChatRequest(string Message);

public record ChatResponse(string Reply, string Mode, DateTime TimestampUtc);

// 5. Service abstraction & implementations
public interface IChatService
{
    Task<ChatResponse> GetReplyAsync(string userMessage);
}

public class MockChatService : IChatService
{
    public async Task<ChatResponse> GetReplyAsync(string userMessage)
    {
        await Task.Delay(150);

        return new ChatResponse(
            Reply: $"[Day 1 Mock AI] You said: \"{userMessage}\". Backend C# Minimal API is working!",
            Mode: "mock",
            TimestampUtc: DateTime.UtcNow
        );
    }
}

public class FoundryChatService : IChatService
{
    private readonly IChatClient _agentClient;
    private readonly List<AITool> _tools = [];

    public FoundryChatService(
        string foundryEndpoint,
        string deployment,
        string? searchEndpoint,
        string searchIndex)
    {
        var credential = new DefaultAzureCredential();
        IChatClient innerClient = new AzureOpenAIClient(new Uri(foundryEndpoint), credential)
            .GetChatClient(deployment)
            .AsIChatClient();

        _agentClient = new ChatClientBuilder(innerClient)
            .UseFunctionInvocation()
            .Build();

        _tools.Add(AIFunctionFactory.Create(
            OrderTools.GetOrderStatus,
            name: "GetOrderStatus",
            description: "Looks up the current shipping status and ETA for a customer order ID (for example, ORD-102)."
        ));

        if (!string.IsNullOrWhiteSpace(searchEndpoint))
        {
            var searchClient = new SearchClient(new Uri(searchEndpoint), searchIndex, credential);
            var ragTool = new CompanySearchTools(searchClient);
            _tools.Add(AIFunctionFactory.Create(
                ragTool.SearchCompanyDocs,
                name: "SearchCompanyDocs",
                description: "Searches PRONATIVE AI company policies, refund rules, shipping SLAs, and support hours using Azure AI Search."
            ));
        }
    }

    public async Task<ChatResponse> GetReplyAsync(string userMessage)
    {
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System,
                "You are a helpful PRONATIVE AI assistant. " +
                "Use GetOrderStatus for order IDs and SearchCompanyDocs for company policies, refunds, shipping SLAs, or support hours. " +
                "Answer strictly from tool results when available."),
            new(ChatRole.User, userMessage)
        };

        var options = new ChatOptions { Tools = _tools };
        Microsoft.Extensions.AI.ChatResponse aiResponse = await _agentClient.GetResponseAsync(messages, options);

        return new ChatResponse(
            Reply: aiResponse.Text ?? "(empty response)",
            Mode: "foundry+rag",
            TimestampUtc: DateTime.UtcNow
        );
    }
}

public static class OrderTools
{
    private static readonly Dictionary<string, object> Orders = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ORD-101"] = new { orderId = "ORD-101", item = "Wireless Headset", status = "Delivered", eta = "Delivered Dec 20" },
        ["ORD-102"] = new { orderId = "ORD-102", item = "AI Onboarding Kit", status = "Shipped", eta = "Arriving tomorrow" },
        ["ORD-103"] = new { orderId = "ORD-103", item = "USB-C Dock", status = "Processing", eta = "Ships in 2 days" }
    };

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

public class CompanySearchTools(SearchClient searchClient)
{
    public async Task<string> SearchCompanyDocs(
        [Description("Search keywords for PRONATIVE policies, refunds, shipping SLA, or support hours.")] string query)
    {
        var options = new SearchOptions { Size = 3 };
        SearchResults<SearchDocument> results = await searchClient.SearchAsync<SearchDocument>(query, options);

        var matches = new List<object>();
        await foreach (SearchResult<SearchDocument> item in results.GetResultsAsync())
        {
            matches.Add(new
            {
                title = item.Document["title"],
                category = item.Document["category"],
                content = item.Document["content"]
            });
        }

        return JsonSerializer.Serialize(matches);
    }
}
