"use client";

import { useState } from "react";
import { useRouter } from "next/navigation";

const apiBase = process.env.NEXT_PUBLIC_API_BASE_URL ?? "http://localhost:5044";

export function RefreshBluesky() {
  const router = useRouter();
  const [pending, setPending] = useState(false);
  const [error, setError] = useState("");

  async function refresh() {
    setPending(true);
    setError("");
    try {
      const response = await fetch(`${apiBase}/api/snapshots/bluesky/process`, { method: "POST" });
      if (!response.ok) {
        const problem = await response.json().catch(() => null);
        setError(problem?.detail ?? "Could not refresh the Bluesky sample. Please retry.");
        return;
      }
      router.replace("/?snapshot=bluesky");
      router.refresh();
    } catch {
      setError("Could not reach the API. Check that the backend is running.");
    } finally {
      setPending(false);
    }
  }

  return (
    <div className="bluesky-refresh">
      <button type="button" onClick={refresh} disabled={pending}>
        {pending ? "Collecting posts and replies…" : "Refresh Bluesky sample"}
      </button>
      {error && <p role="alert">{error}</p>}
    </div>
  );
}
