export default function MessageBubble({ role, text, timestamp }) {
  const isUser = role === "user";

  return (
    <div className={`message ${isUser ? "message-user" : "message-assistant"}`}>
      <div className="message-role">{isUser ? "You" : "PRONATIVE AI"}</div>
      <div className="message-text">{text}</div>
      {timestamp && <div className="message-time">{timestamp}</div>}
    </div>
  );
}

