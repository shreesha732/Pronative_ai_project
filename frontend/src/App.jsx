import { useEffect, useState } from "react";
import MessageBubble from "./components/MessageBubble.jsx";

const API_BASE_URL = "http://localhost:5243";

export default function App() {
  const [healthStatus, setHealthStatus] = useState("checking...");
  const [messages, setMessages] = useState([]);
  const [input, setInput] = useState("");
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");

  // Check backend health once when the component first mounts
  useEffect(() => {
    async function checkHealth() {
      try {
        const res = await fetch(`${API_BASE_URL}/health`);
        if (!res.ok) throw new Error(`HTTP ${res.status}`);
        const data = await res.json();
        setHealthStatus(`${data.status} (${data.service})`);
      } catch {
        setHealthStatus("offline — start backend on port 5243");
      }
    }

    checkHealth();
  }, []);

  async function handleSend(e) {
    e.preventDefault();
    const trimmed = input.trim();
    if (!trimmed || loading) return;

    setError("");
    setMessages((prev) => [...prev, { role: "user", text: trimmed }]);
    setInput("");
    setLoading(true);

    try {
      const res = await fetch(`${API_BASE_URL}/chat`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ message: trimmed })
      });

      if (!res.ok) {
        throw new Error(`Backend returned HTTP ${res.status}`);
      }

      const data = await res.json();
      setMessages((prev) => [
        ...prev,
        {
          role: "assistant",
          text: data.reply,
          timestamp: new Date(data.timestampUtc).toLocaleTimeString()
        }
      ]);
    } catch (err) {
      setError(err.message || "Failed to reach backend.");
    } finally {
      setLoading(false);
    }
  }

  return (
    <div className="container">
      <header className="header">
        <h1>PRONATIVE AI — Day 1 Chat</h1>
        <span className="health-badge">Backend: {healthStatus}</span>
      </header>

      <main className="chat-box">
        {messages.length === 0 && (
          <p className="empty-state">Send a message to test the C# Minimal API.</p>
        )}
        {messages.map((msg, index) => (
          <MessageBubble
            key={index}
            role={msg.role}
            text={msg.text}
            timestamp={msg.timestamp}
          />
        ))}
        {loading && <p className="loading">Waiting for backend...</p>}
        {error && <p className="error">Error: {error}</p>}
      </main>

      <form className="chat-form" onSubmit={handleSend}>
        <input
          type="text"
          value={input}
          onChange={(e) => setInput(e.target.value)}
          placeholder="Ask something..."
          disabled={loading}
        />
        <button type="submit" disabled={loading || !input.trim()}>
          Send
        </button>
      </form>
    </div>
  );
}

