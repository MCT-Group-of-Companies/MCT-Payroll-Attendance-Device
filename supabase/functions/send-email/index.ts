// Supabase Edge Function: send-email
// Keeps BREVO_API_KEY and BREVO_FROM_EMAIL on the server instead of desktop clients.

interface SendEmailPayload {
  toEmail?: string;
  toName?: string;
  subject?: string;
  htmlContent?: string;
  textContent?: string;
}

const BREVO_ENDPOINT = "https://api.brevo.com/v3/smtp/email";

Deno.serve(async (req: Request) => {
  if (req.method !== "POST") {
    return jsonResponse({ error: "Method not allowed" }, 405);
  }

  const expectedRelaySecret = Deno.env.get("EMAIL_RELAY_SECRET")?.trim();
  if (expectedRelaySecret) {
    const providedSecret = req.headers.get("x-relay-secret")?.trim();
    if (!providedSecret || providedSecret !== expectedRelaySecret) {
      return jsonResponse({ error: "Unauthorized" }, 401);
    }
  }

  const brevoApiKey = Deno.env.get("BREVO_API_KEY")?.trim();
  const fromEmail = Deno.env.get("BREVO_FROM_EMAIL")?.trim();
  const fromName = Deno.env.get("BREVO_FROM_NAME")?.trim() || "MCT Payroll & Attendance";

  if (!brevoApiKey || !fromEmail) {
    return jsonResponse({ error: "Server email configuration is incomplete." }, 500);
  }

  let body: SendEmailPayload;
  try {
    body = await req.json();
  } catch {
    return jsonResponse({ error: "Invalid JSON payload." }, 400);
  }

  const toEmail = body.toEmail?.trim();
  const toName = body.toName?.trim();
  const subject = body.subject?.trim();
  const htmlContent = body.htmlContent;
  const textContent = body.textContent;

  if (!toEmail || !subject || (!htmlContent && !textContent)) {
    return jsonResponse(
      { error: "toEmail, subject, and htmlContent or textContent are required." },
      400,
    );
  }

  const brevoPayload: Record<string, unknown> = {
    sender: { email: fromEmail, name: fromName },
    to: [toName ? { email: toEmail, name: toName } : { email: toEmail }],
    subject,
  };

  if (htmlContent) {
    brevoPayload.htmlContent = htmlContent;
  } else if (textContent) {
    brevoPayload.textContent = textContent;
  }

  const brevoResponse = await fetch(BREVO_ENDPOINT, {
    method: "POST",
    headers: {
      "api-key": brevoApiKey,
      "accept": "application/json",
      "content-type": "application/json",
    },
    body: JSON.stringify(brevoPayload),
  });

  const responseText = await brevoResponse.text();
  if (!brevoResponse.ok) {
    return jsonResponse(
      { error: "Brevo API request failed.", status: brevoResponse.status, detail: responseText },
      502,
    );
  }

  return jsonResponse({ ok: true, brevo: safeParseJson(responseText) }, 200);
});

function jsonResponse(data: unknown, status: number): Response {
  return new Response(JSON.stringify(data), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

function safeParseJson(raw: string): unknown {
  try {
    return JSON.parse(raw);
  } catch {
    return raw;
  }
}
