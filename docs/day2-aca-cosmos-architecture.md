# Day 2 Architecture: Azure Container Apps → Cosmos DB (Passwordless Managed Identity)

## Architecture Diagram

```mermaid
flowchart LR
    User["User / React UI"] -->|HTTPS| Ingress["ACA Ingress (HTTPS)"]
    Ingress --> ACA["Azure Container Apps<br/>(C# Minimal API Container)"]

    subgraph Identity["Microsoft Entra ID"]
        UAMI["User-Assigned Managed Identity<br/>(e.g., id-pronative-api)"]
        RBAC["Cosmos DB Built-in Data Contributor<br/>(RBAC Role Assignment)"]
    end

    ACA -.->|"1. Attached Identity"| UAMI
    ACA -->|"2. DefaultAzureCredential<br/>requests short-lived token"| EntraToken["Entra ID Token Endpoint"]
    EntraToken -->|"3. Returns access token"| ACA
    UAMI --- RBAC

    ACA -->|"4. HTTPS + Bearer Token<br/>(No connection string / no key!)"| Cosmos["Azure Cosmos DB for NoSQL<br/>Database: pronative-db<br/>Container: chats<br/>Partition Key: /sessionId"]
```

---

## Plain-English Explanation (For Your Review)

### 1. Azure Resource Hierarchy
* **Management Group:** Top-level governance/policy container for multiple subscriptions.
* **Subscription:** Billing and quota boundary where Azure services live.
* **Resource Group:** A logical folder (e.g., `rg-pronative-dev`) holding related resources (ACA, Managed Identity, Cosmos DB) so you can manage or delete them together.

### 2. Why Azure Container Apps (ACA) Instead of a Virtual Machine (VM)?
* **VM (IaaS):** You manage OS patches, scaling scripts, and pay 24/7 even when nobody is using the app.
* **ACA (Serverless Containers):** Runs our Docker container without managing servers, includes built-in HTTPS **ingress**, and uses **KEDA** to auto-scale up under load or **scale to zero** when idle.

### 3. Why User-Assigned Managed Identity + `DefaultAzureCredential`?
* **The Old (Risky) Way:** Storing a Cosmos DB connection string or primary key in `.env` or `appsettings.json`. If leaked, anyone can read/delete your database, and rotating keys breaks the app.
* **The Passwordless Way:**
  1. We create a **User-Assigned Managed Identity** in Microsoft Entra ID and attach it to our Container App. *(Why User-Assigned instead of System-Assigned? Its lifecycle is independent of the container app—if you recreate the app or share the identity across multiple services, the permissions stay intact.)*
  2. We grant that identity an **RBAC role** (e.g., *Cosmos DB Built-in Data Contributor*) on the Cosmos DB account.
  3. In C#, `new DefaultAzureCredential()` automatically fetches a short-lived Entra ID token at runtime—**no secrets in code, Docker image, or environment variables**.

### 4. Azure Cosmos DB for NoSQL Design
* Stores **JSON documents** (natural fit for chat messages and agent session state).
* **Partition Key (`/sessionId`):** Groups all messages for one chat conversation together on the same physical partition for fast, low-cost (**RU** = Request Unit) reads and writes.

