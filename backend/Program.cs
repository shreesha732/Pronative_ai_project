var builder = WebApplication.CreateBuilder(args);

// 1. Register services with Dependency Injection (DI)
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowLocalFrontend", policy =>
    {
        policy.WithOrigins("http://localhost:5173")
              .AllowAnyHeader()
              .AllowAnyMethod();
    });
});

builder.Services.AddSingleton<IChatService, MockChatService>();

var app = builder.Build();

// 2. Enable CORS middleware before mapping routes
app.UseCors("AllowLocalFrontend");

// 3. Minimal API endpoints
app.MapGet("/health", () =>
{
    return Results.Ok(new
    {
        status = "ok",
        service = "pronative-backend",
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

// 4. Request/Response DTOs (automatically serialized/deserialized as JSON)
public record ChatRequest(string Message);

public record ChatResponse(string Reply, string Mode, DateTime TimestampUtc);

// 5. Service abstraction + Day 1 mock implementation (replaced by Agent Framework later)
public interface IChatService
{
    Task<ChatResponse> GetReplyAsync(string userMessage);
}

public class MockChatService : IChatService
{
    public async Task<ChatResponse> GetReplyAsync(string userMessage)
    {
        // Simulate async I/O (like calling an LLM API)
        await Task.Delay(150);

        return new ChatResponse(
            Reply: $"[Day 1 Mock AI] You said: \"{userMessage}\". Backend C# Minimal API is working!",
            Mode: "mock",
            TimestampUtc: DateTime.UtcNow
        );
    }
}
