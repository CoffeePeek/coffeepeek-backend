export default {
  async fetch(request, env) {
    const url = new URL(request.url);

    const telegramMethod = url.pathname.slice("/telegram/".length);
    if (request.method === "POST" && url.pathname.startsWith("/telegram/") &&
        ["sendMessage", "sendPhoto", "sendDocument", "getUpdates", "answerCallbackQuery",
          "editMessageReplyMarkup"].includes(telegramMethod)) {
      const token = env.TELEGRAM_MODERATION_BOT_TOKEN;
      if (!token) return new Response("Telegram relay is not configured", { status: 503 });
      if (request.headers.get("authorization") !== `Bearer ${token}`)
        return new Response("Unauthorized", { status: 401 });

      try {
        const response = await fetch(`https://api.telegram.org/bot${token}/${telegramMethod}`, {
          method: "POST",
          headers: { "content-type": request.headers.get("content-type") || "application/json" },
          body: request.body,
          redirect: "manual",
        });
        if (response.status >= 300 && response.status < 400)
          return new Response("Telegram upstream redirect refused", { status: 502 });
        return response;
      } catch {
        // Upstream errors can contain the Bot API URL and its secret token.
        return new Response("Telegram upstream unavailable", { status: 502 });
      }
    }

    if (request.method === "POST" && url.pathname === "/v1/chat/completions") {
      const authorization = request.headers.get("authorization");
      if (!authorization || !/^Bearer\s+\S+$/i.test(authorization))
        return new Response("Unauthorized", { status: 401 });

      try {
        const response = await fetch("https://api.openai.com/v1/chat/completions", {
          method: "POST",
          headers: { "content-type": "application/json", authorization },
          body: request.body,
          redirect: "manual",
        });
        if (response.status >= 300 && response.status < 400)
          return new Response("OpenAI upstream redirect refused", { status: 502 });
        return response;
      } catch {
        return new Response("OpenAI upstream unavailable", { status: 502 });
      }
    }

    const ok =
      request.method === "POST" &&
      url.pathname.startsWith("/v1beta/models/") &&
      /^\/v1beta\/models\/[A-Za-z0-9._-]+:generateContent$/.test(url.pathname);
    if (!ok) return new Response("Not found", { status: 404 });

    const upstreamPath = request.headers.get("x-coffeepeek-gemini-stream") === "1"
      ? url.pathname.replace(":generateContent", ":streamGenerateContent")
      : url.pathname;
    const target = new URL("https://generativelanguage.googleapis.com" + upstreamPath + url.search);
    if (upstreamPath !== url.pathname) target.searchParams.set("alt", "sse");
    const headers = new Headers();
    const contentType = request.headers.get("content-type");
    if (contentType) headers.set("content-type", contentType);
    const apiKey = request.headers.get("x-goog-api-key");
    if (apiKey) headers.set("x-goog-api-key", apiKey);

    try {
      // Preserve streaming bodies: awaiting response.text()/json() here recreates the proxy timeout.
      const response = await fetch(target.href, { method: "POST", headers, body: request.body,
        redirect: "manual", signal: request.signal });
      if (response.status >= 300 && response.status < 400)
        return new Response("Gemini upstream redirect refused", { status: 502 });
      return response;
    } catch {
      return new Response("Gemini upstream unavailable", { status: 502 });
    }
  },
};
