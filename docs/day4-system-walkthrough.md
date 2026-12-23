# Day 4: 1-Page End-to-End System Walkthrough

## End-to-End Request Lifecycle
```text
React UI → C# API (Azure Container Apps) → Microsoft Agent Framework
  ├── Auth: User-Assigned Managed Identity + DefaultAzureCredential (Entra ID)
  ├── Retrieval: Azure AI Search (Hybrid + Semantic Reranking)
  ├── Reasoning: Microsoft Foundry (Deployed LLM + Safety Guardrails)
  ├── Tools & State: C# Tools (e.g. GetOrderStatus) + Cosmos DB (/sessionId)
  └── Telemetry: OpenTelemetry/OpenInference → Langfuse & Azure Monitor
```

---

## Step-by-Step: What Happens When a User Submits a Prompt

1. **Frontend (`React UI`):**
   The user types *"Where is my order ORD-102?"* and submits the form. React updates local state (`useState`) and sends an HTTPS `POST /chat` JSON request to the C# Minimal API.
2. **Ingress & Compute (`Azure Container Apps`):**
   ACA's managed HTTPS ingress routes the request to our containerized .NET 9 Minimal API (packaged with a multi-stage `Dockerfile`). ACA scales replicas automatically with KEDA (including scale-to-zero when idle).
3. **Passwordless Authentication (`Entra ID + Managed Identity`):**
   The C# backend never reads stored database keys or API keys from code. Instead, `DefaultAzureCredential` uses the container's **User-Assigned Managed Identity** to fetch short-lived Microsoft Entra ID tokens for Cosmos DB, Azure AI Search, and Microsoft Foundry.
4. **Session State (`Azure Cosmos DB for NoSQL`):**
   The API loads the user's conversation history from Cosmos DB using the `/sessionId` **partition key** for fast, low-RU single-partition reads, and saves the new turn afterward.
5. **Agent Orchestration (`Microsoft Agent Framework`):**
   The agent combines system instructions, conversation history, **RAG context** (from **Azure AI Search** hybrid keyword + vector search with semantic reranking), and registered C# tool schemas (`GetOrderStatus`).
6. **Model Inference & Tool Calling (`Microsoft Foundry`):**
   Foundry hosts the LLM and applies content-safety guardrails separately from app code. The LLM requests `GetOrderStatus(orderId: "ORD-102")`, the C# agent executes the local function, returns the JSON result to the LLM, and the LLM generates the final grounded response back to React.
7. **Dual Observability (`Langfuse` vs. `Azure Monitor`):**
   * **OpenTelemetry + OpenInference → Langfuse:** Exports nested spans (`AgentRun` → `LLM.Plan` → `Tool.GetOrderStatus` → `LLM.Synthesize`) to inspect prompts, tool-call order, latency, and token cost.
   * **Application Insights + Log Analytics → Azure Monitor:** Tracks HTTP 500s, container CPU/memory, and infrastructure logs queried with **KQL** (e.g., `requests | where success == false | summarize count() by resultCode`).

