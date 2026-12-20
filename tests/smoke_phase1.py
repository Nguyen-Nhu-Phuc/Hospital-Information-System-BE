"""HTTP smoke test for a local synthetic Phase 1 development database."""

import json
import pathlib
import secrets
import urllib.error
import urllib.request


def settings():
    for directory in [pathlib.Path.cwd(), *pathlib.Path.cwd().parents]:
        file = directory / ".env.local"
        if file.exists():
            return dict(line.split("=", 1) for line in file.read_text().splitlines() if "=" in line and not line.startswith("#"))
    raise RuntimeError("Missing .env.local")


def call(method, route, payload=None, token=None):
    headers = {"Content-Type": "application/json"}
    if token:
        headers["Authorization"] = "Bearer " + token
    request = urllib.request.Request(
        "http://127.0.0.1:5187" + route,
        data=None if payload is None else json.dumps(payload).encode(),
        headers=headers,
        method=method,
    )
    try:
        with urllib.request.urlopen(request, timeout=10) as response:
            body = response.read()
            return response.status, json.loads(body) if body and response.headers.get_content_type() == "application/json" else None
    except urllib.error.HTTPError as error:
        return error.code, None


def check(name, actual, expected):
    print(f"{name}: {actual} (expected {expected})")
    if actual != expected:
        raise AssertionError(name)


config = settings()
status, admin = call("POST", "/api/v1/auth/login", {
    "email": config["Bootstrap__AdminEmail"],
    "password": config["Bootstrap__AdminPassword"],
})
check("admin login", status, 200)
admin_token = admin["accessToken"]

status, _ = call("GET", "/api/v1/departments")
check("anonymous organization access", status, 401)
status, _ = call("GET", "/health/ready", token=admin_token)
check("database readiness", status, 200)
status, _ = call("GET", "/api/v1/services?search=missing&size=5", token=admin_token)
check("service search", status, 200)

email = f"synthetic-{secrets.token_hex(8)}@example.invalid"
password = "Mc!" + secrets.token_urlsafe(24) + "9"
status, user = call("POST", "/api/v1/users", {
    "email": email, "password": password, "role": "ITSupport", "departmentId": None,
}, admin_token)
check("create synthetic IT account", status, 201)

status, auth = call("POST", "/api/v1/auth/login", {"email": email, "password": password})
check("IT login", status, 200)
it_token = auth["accessToken"]
status, _ = call("GET", "/api/v1/departments", token=it_token)
check("IT forbidden from organization", status, 403)
status, _ = call("PUT", f"/api/v1/users/{user['id']}/roles", {"roles": ["ITSupport", "Receptionist"]}, admin_token)
check("assign additional role", status, 200)
status, _ = call("GET", "/api/v1/auth/me", token=it_token)
check("role change revokes old access token", status, 401)
status, auth = call("POST", "/api/v1/auth/login", {"email": email, "password": password})
check("login after role change", status, 200)
it_token = auth["accessToken"]
status, _ = call("GET", "/api/v1/departments", token=it_token)
check("new role grants organization access", status, 200)

status, _ = call("PUT", f"/api/v1/users/{user['id']}/state", {"isActive": False}, admin_token)
check("disable IT account", status, 200)
status, _ = call("GET", "/api/v1/auth/me", token=it_token)
check("disabled account token rejected", status, 401)

department_codes = ["S" + secrets.token_hex(5).upper() for _ in range(2)]
departments = []
for code in department_codes:
    status, department = call("POST", "/api/v1/departments", {"code": code, "name": "Synthetic scope department"}, admin_token)
    check("create scope department", status, 201)
    departments.append(department)
status, employee = call("POST", "/api/v1/employees", {
    "departmentId": departments[1]["id"], "code": "E" + secrets.token_hex(5).upper(),
    "fullName": "Synthetic Employee", "userId": None,
}, admin_token)
check("create cross-department employee", status, 201)
email = f"reception-{secrets.token_hex(8)}@example.invalid"
password = "Mc!" + secrets.token_urlsafe(24) + "9"
status, _ = call("POST", "/api/v1/users", {
    "email": email, "password": password, "role": "Receptionist", "departmentId": departments[0]["id"],
}, admin_token)
check("create scoped receptionist", status, 201)
status, auth = call("POST", "/api/v1/auth/login", {"email": email, "password": password})
check("receptionist login", status, 200)
status, _ = call("GET", f"/api/v1/employees/{employee['id']}", token=auth["accessToken"])
check("cross-department employee hidden", status, 404)
