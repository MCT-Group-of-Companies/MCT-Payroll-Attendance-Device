// Supabase Edge Function: manage-auth-user
// Handles Admin user creation, updates, and deletion in Supabase Auth (auth.users)
// so SUPABASE_SERVICE_ROLE_KEY stays on the server instead of desktop clients.

interface ManageAuthUserPayload {
  action?: "create" | "update" | "delete";
  authUserId?: string;
  email?: string;
  password?: string;
  role?: string;
  fullName?: string;
  isActive?: boolean;
}

interface SupabaseAuthUser {
  id: string;
  email?: string;
}

interface EmployeeRoleRow {
  employee_id: number;
  role: string;
  status: string;
}

Deno.serve(async (req: Request) => {
  if (req.method !== "POST") {
    return jsonResponse({ error: "Method not allowed" }, 405);
  }

  const supabaseUrl = Deno.env.get("SUPABASE_URL")?.trim().replace(/\/+$/, "");
  const serviceRoleKey = Deno.env.get("SUPABASE_SERVICE_ROLE_KEY")?.trim();
  if (!supabaseUrl || !serviceRoleKey) {
    return jsonResponse({ error: "Server Supabase configuration is incomplete." }, 500);
  }

  const expectedSecret = Deno.env.get("AUTH_ADMIN_SECRET")?.trim();
  if (expectedSecret) {
    const providedSecret = req.headers.get("x-relay-secret")?.trim();
    if (!providedSecret || providedSecret !== expectedSecret) {
      return jsonResponse({ error: "Unauthorized" }, 401);
    }
  }

  const authHeader = req.headers.get("Authorization")?.trim();
  if (!authHeader || !authHeader.toLowerCase().startsWith("bearer ")) {
    return jsonResponse({ error: "Missing bearer access token." }, 401);
  }
  const callerJwt = authHeader.slice(7).trim();
  if (!callerJwt) {
    return jsonResponse({ error: "Missing bearer access token." }, 401);
  }

  // Verify the caller's Supabase Auth JWT
  const callerResp = await fetch(`${supabaseUrl}/auth/v1/user`, {
    method: "GET",
    headers: {
      "apikey": serviceRoleKey,
      "Authorization": `Bearer ${callerJwt}`,
    },
  });

  if (!callerResp.ok) {
    return jsonResponse({ error: "Invalid or expired Supabase session." }, 401);
  }

  const callerUser = (await callerResp.json()) as SupabaseAuthUser;
  if (!callerUser?.id) {
    return jsonResponse({ error: "Unable to resolve caller identity." }, 401);
  }

  // Verify caller is an ACTIVE ADMIN in public.employees
  const empResp = await fetch(
    `${supabaseUrl}/rest/v1/employees?auth_user_id=eq.${encodeURIComponent(callerUser.id)}&select=employee_id,role,status`,
    {
      method: "GET",
      headers: {
        "apikey": serviceRoleKey,
        "Authorization": `Bearer ${serviceRoleKey}`,
      },
    },
  );

  if (!empResp.ok) {
    return jsonResponse({ error: "Unable to verify caller permissions." }, 502);
  }

  const empRows = (await empResp.json()) as EmployeeRoleRow[];
  const callerEmp = empRows[0];
  if (
    !callerEmp ||
    callerEmp.role?.toUpperCase() !== "ADMIN" ||
    callerEmp.status?.toUpperCase() !== "ACTIVE"
  ) {
    return jsonResponse({ error: "Forbidden: Active ADMIN role required." }, 403);
  }

  let body: ManageAuthUserPayload;
  try {
    body = await req.json();
  } catch {
    return jsonResponse({ error: "Invalid JSON payload." }, 400);
  }

  const action = body.action;
  if (action === "create") {
    const email = body.email?.trim().toLowerCase();
    const password = body.password;
    const role = body.role?.trim().toUpperCase();
    const fullName = body.fullName?.trim();

    if (!email || !password || !role) {
      return jsonResponse({ error: "email, password, and role are required." }, 400);
    }

    const createPayload: Record<string, unknown> = {
      email,
      password,
      email_confirm: true,
      app_metadata: { role },
      user_metadata: fullName ? { full_name: fullName } : {},
    };
    if (body.isActive === false) {
      createPayload.ban_duration = "876000h";
    }

    const resp = await fetch(`${supabaseUrl}/auth/v1/admin/users`, {
      method: "POST",
      headers: {
        "apikey": serviceRoleKey,
        "Authorization": `Bearer ${serviceRoleKey}`,
        "Content-Type": "application/json",
      },
      body: JSON.stringify(createPayload),
    });

    const text = await resp.text();
    if (!resp.ok) {
      return jsonResponse(
        { error: "Failed to create Supabase Auth user.", status: resp.status, detail: safeParseJson(text) },
        resp.status >= 400 && resp.status < 500 ? resp.status : 502,
      );
    }

    const created = safeParseJson(text) as SupabaseAuthUser;
    return jsonResponse({ ok: true, authUserId: created.id }, 200);
  }

  if (action === "update") {
    const authUserId = body.authUserId?.trim();
    if (!authUserId) {
      return jsonResponse({ error: "authUserId is required for update." }, 400);
    }

    const updatePayload: Record<string, unknown> = {};
    if (body.email?.trim()) {
      updatePayload.email = body.email.trim().toLowerCase();
      updatePayload.email_confirm = true;
    }
    if (body.password) {
      updatePayload.password = body.password;
    }
    if (body.role?.trim()) {
      updatePayload.app_metadata = { role: body.role.trim().toUpperCase() };
    }
    if (body.fullName?.trim()) {
      updatePayload.user_metadata = { full_name: body.fullName.trim() };
    }
    if (typeof body.isActive === "boolean") {
      updatePayload.ban_duration = body.isActive ? "none" : "876000h";
    }

    const resp = await fetch(`${supabaseUrl}/auth/v1/admin/users/${encodeURIComponent(authUserId)}`, {
      method: "PUT",
      headers: {
        "apikey": serviceRoleKey,
        "Authorization": `Bearer ${serviceRoleKey}`,
        "Content-Type": "application/json",
      },
      body: JSON.stringify(updatePayload),
    });

    const text = await resp.text();
    if (!resp.ok) {
      return jsonResponse(
        { error: "Failed to update Supabase Auth user.", status: resp.status, detail: safeParseJson(text) },
        resp.status >= 400 && resp.status < 500 ? resp.status : 502,
      );
    }

    return jsonResponse({ ok: true, authUserId }, 200);
  }

  if (action === "delete") {
    const authUserId = body.authUserId?.trim();
    if (!authUserId) {
      return jsonResponse({ error: "authUserId is required for delete." }, 400);
    }

    const resp = await fetch(`${supabaseUrl}/auth/v1/admin/users/${encodeURIComponent(authUserId)}`, {
      method: "DELETE",
      headers: {
        "apikey": serviceRoleKey,
        "Authorization": `Bearer ${serviceRoleKey}`,
      },
    });

    if (!resp.ok && resp.status !== 404) {
      const text = await resp.text();
      return jsonResponse(
        { error: "Failed to delete Supabase Auth user.", status: resp.status, detail: safeParseJson(text) },
        resp.status >= 400 && resp.status < 500 ? resp.status : 502,
      );
    }

    return jsonResponse({ ok: true }, 200);
  }

  return jsonResponse({ error: "Unsupported action. Use create, update, or delete." }, 400);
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
