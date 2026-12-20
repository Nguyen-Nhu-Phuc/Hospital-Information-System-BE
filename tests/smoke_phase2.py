"""Synthetic reception-to-encounter HTTP workflow for a local development database."""

import datetime
import base64
import json
import pathlib
import secrets
import urllib.error
import urllib.request
import urllib.parse


settings = {}
for directory in [pathlib.Path.cwd(), *pathlib.Path.cwd().parents]:
    file = directory / ".env.local"
    if file.exists():
        settings = dict(line.split("=", 1) for line in file.read_text().splitlines() if "=" in line and not line.startswith("#"))
        break
if not settings:
    raise RuntimeError("Missing .env.local")


def call(method, path, payload=None, token=None):
    headers = {"Content-Type": "application/json"}
    if token:
        headers["Authorization"] = "Bearer " + token
    request = urllib.request.Request(
        "http://127.0.0.1:5187" + path,
        data=None if payload is None else json.dumps(payload).encode(),
        headers=headers,
        method=method,
    )
    try:
        with urllib.request.urlopen(request, timeout=15) as response:
            body = response.read()
            return response.status, json.loads(body) if body and response.headers.get_content_type() == "application/json" else None
    except urllib.error.HTTPError as error:
        body = error.read()
        return error.code, json.loads(body) if body and error.headers.get_content_type() in ("application/problem+json", "application/json") else body.decode(errors="replace")[:300]


def expect(name, actual, expected):
    print(f"{name}: {actual} (expected {expected})")
    if actual != expected:
        raise AssertionError(name)


status, auth = call("POST", "/api/v1/auth/login", {
    "email": settings["Bootstrap__AdminEmail"], "password": settings["Bootstrap__AdminPassword"],
})
expect("admin login", status, 200)
token = auth["accessToken"]

patient_name = "Synthetic Nguyễn Test " + secrets.token_hex(5)
status, patient = call("POST", "/api/v1/patients", {
    "fullName": patient_name, "dateOfBirth": "1990-04-10", "sex": "Female",
    "phone": "0900000000", "address": "Synthetic address",
    "emergencyContact": {"name": "Synthetic Contact", "relationship": "Sibling", "phone": "0900000001"},
    "insurance": None,
}, token)
expect("create patient", status, 201)
status, candidates = call("GET", f"/api/v1/patients/duplicate-candidates?fullName={urllib.parse.quote(patient_name)}&dateOfBirth=1990-04-10&phone=0900000000", token=token)
expect("review duplicate patient candidates", status, 200)
if not any(item["id"] == patient["id"] for item in candidates):
    raise AssertionError("Patient duplicate candidate was not found")
status, detail = call("GET", f"/api/v1/patients/{patient['id']}", token=token)
expect("patient detail", status, 200)
if len(detail["emergencyContacts"]) != 1:
    raise AssertionError("Emergency contact missing from patient detail")
status, _ = call("PUT", f"/api/v1/patients/{patient['id']}/contacts/{detail['emergencyContacts'][0]['id']}", {
    "name": "Synthetic Contact Updated", "relationship": "Sibling", "phone": "0900000001",
}, token)
expect("update emergency contact", status, 204)
insurance = {"provider": "Synthetic insurer", "policyNumber": "SYN-" + secrets.token_hex(8), "expiresOn": None}
status, _ = call("POST", f"/api/v1/patients/{patient['id']}/insurance", insurance, token)
expect("add patient insurance", status, 201)
status, _ = call("POST", f"/api/v1/patients/{patient['id']}/insurance", insurance, token)
expect("reject duplicate insurance", status, 409)
status, detail = call("GET", f"/api/v1/patients/{patient['id']}", token=token)
expect("patient detail with insurance", status, 200)
status, _ = call("PUT", f"/api/v1/patients/{patient['id']}/insurance/{detail['insurance'][0]['id']}", {
    "provider": "Synthetic insurer updated", "policyNumber": insurance["policyNumber"], "expiresOn": None,
}, token)
expect("update insurance", status, 204)

suffix = secrets.token_hex(5).upper()
status, department = call("POST", "/api/v1/departments", {"code": "D" + suffix, "name": "Synthetic Clinic"}, token)
expect("create department", status, 201)
doctor_email = f"doctor-{secrets.token_hex(8)}@example.invalid"
doctor_password = "Mc!" + secrets.token_urlsafe(24) + "9"
status, doctor_user = call("POST", "/api/v1/users", {
    "email": doctor_email, "password": doctor_password, "role": "Doctor", "departmentId": department["id"],
}, token)
expect("create assigned doctor account", status, 201)
status, employee = call("POST", "/api/v1/employees", {
    "departmentId": department["id"], "code": "E" + suffix,
    "fullName": "Synthetic Doctor", "userId": doctor_user["id"],
}, token)
expect("create employee", status, 201)
status, doctor = call("POST", "/api/v1/doctors", {
    "employeeId": employee["id"], "licenseNumber": "L" + suffix, "specialty": "General",
}, token)
expect("create doctor", status, 201)
nurse_email = f"nurse-{secrets.token_hex(8)}@example.invalid"
nurse_password = "Mc!" + secrets.token_urlsafe(24) + "9"
status, nurse_user = call("POST", "/api/v1/users", {
    "email": nurse_email, "password": nurse_password, "role": "Nurse", "departmentId": department["id"],
}, token)
expect("create assigned nurse account", status, 201)
status, _ = call("POST", "/api/v1/employees", {
    "departmentId": department["id"], "code": "N" + suffix,
    "fullName": "Synthetic Nurse", "userId": nurse_user["id"],
}, token)
expect("create nurse employee", status, 201)
status, nurse_auth = call("POST", "/api/v1/auth/login", {"email": nurse_email, "password": nurse_password})
expect("assigned nurse login", status, 200)

start = datetime.datetime.now(datetime.timezone.utc) + datetime.timedelta(minutes=30)
end = start + datetime.timedelta(minutes=30)
appointment_input = {
    "patientId": patient["id"], "departmentId": department["id"],
    "doctorProfileId": doctor["id"], "startsAt": start.isoformat(), "endsAt": end.isoformat(),
}
status, appointment = call("POST", "/api/v1/appointments", appointment_input, token)
if status != 201:
    print("appointment error:", appointment)
expect("schedule appointment", status, 201)
status, _ = call("POST", "/api/v1/appointments", appointment_input, token)
expect("reject doctor conflict", status, 409)
status, _ = call("POST", f"/api/v1/appointments/{appointment['id']}/reschedule", {
    "startsAt": (start + datetime.timedelta(minutes=30)).isoformat(),
    "endsAt": (end + datetime.timedelta(minutes=30)).isoformat(),
}, token)
expect("reschedule appointment", status, 200)
status, other_department = call("POST", "/api/v1/departments", {"code": "X" + suffix, "name": "Synthetic Other Clinic"}, token)
expect("create other department", status, 201)
other_nurse_email = f"other-nurse-{secrets.token_hex(8)}@example.invalid"
other_nurse_password = "Mc!" + secrets.token_urlsafe(24) + "9"
status, other_nurse_user = call("POST", "/api/v1/users", {
    "email": other_nurse_email, "password": other_nurse_password, "role": "Nurse", "departmentId": other_department["id"],
}, token)
expect("create other nurse account", status, 201)
status, _ = call("POST", "/api/v1/employees", {
    "departmentId": other_department["id"], "code": "O" + suffix,
    "fullName": "Synthetic Other Nurse", "userId": other_nurse_user["id"],
}, token)
expect("create other nurse employee", status, 201)
status, other_nurse_auth = call("POST", "/api/v1/auth/login", {"email": other_nurse_email, "password": other_nurse_password})
expect("other nurse login", status, 200)
other_email = f"reception-{secrets.token_hex(8)}@example.invalid"
other_password = "Mc!" + secrets.token_urlsafe(24) + "9"
status, _ = call("POST", "/api/v1/users", {
    "email": other_email, "password": other_password, "role": "Receptionist", "departmentId": other_department["id"],
}, token)
expect("create other receptionist", status, 201)
status, other_auth = call("POST", "/api/v1/auth/login", {"email": other_email, "password": other_password})
expect("other receptionist login", status, 200)
status, _ = call("POST", f"/api/v1/appointments/{appointment['id']}/check-in", {}, other_auth["accessToken"])
expect("cross-department check-in forbidden", status, 403)
status, encounter = call("POST", f"/api/v1/appointments/{appointment['id']}/check-in", {}, token)
expect("check in", status, 200)
status, doctor_auth = call("POST", "/api/v1/auth/login", {"email": doctor_email, "password": doctor_password})
expect("assigned doctor login", status, 200)
status, _ = call("GET", f"/api/v1/patients/{patient['id']}", token=doctor_auth["accessToken"])
expect("assigned doctor patient read", status, 200)
status, _ = call("GET", f"/api/v1/appointments/{appointment['id']}", token=doctor_auth["accessToken"])
expect("assigned doctor appointment read", status, 200)
status, unrelated = call("POST", "/api/v1/patients", {
    "fullName": "Synthetic Unassigned Patient", "dateOfBirth": "1992-01-02", "sex": "Unknown",
    "phone": None, "address": None, "emergencyContact": None, "insurance": None,
}, token)
expect("create unrelated patient", status, 201)
status, _ = call("GET", f"/api/v1/patients/{unrelated['id']}", token=doctor_auth["accessToken"])
expect("unassigned patient hidden from doctor", status, 404)
status, _ = call("POST", f"/api/v1/appointments/{appointment['id']}/check-in", {}, token)
expect("reject duplicate check in", status, 409)
status, _ = call("GET", f"/api/v1/queues?departmentId={department['id']}", token=token)
expect("queue listing", status, 200)
status, _ = call("POST", f"/api/v1/encounters/{encounter['id']}/start", {}, token)
expect("start encounter", status, 200)
specialty_services = []
for code_prefix, name, amount in (("LAB", "Synthetic laboratory fee", 20000), ("IMG", "Synthetic imaging fee", 30000)):
    status, specialty_service = call("POST", "/api/v1/services", {
        "code": code_prefix + suffix, "name": name,
    }, token)
    expect(f"create {code_prefix} billing service", status, 201)
    status, _ = call("POST", f"/api/v1/services/{specialty_service['id']}/prices", {
        "amount": amount, "effectiveFrom": (datetime.datetime.now(datetime.timezone.utc) - datetime.timedelta(days=1)).isoformat(), "effectiveTo": None,
    }, token)
    expect(f"price {code_prefix} billing service", status, 201)
    specialty_services.append(specialty_service["id"])
status, lab_test = call("POST", "/api/v1/lab-tests", {
    "code": "LT" + suffix, "name": "Synthetic laboratory test", "category": "Demo",
    "unit": "demo-unit", "referenceText": "Synthetic reference only", "billingServiceId": specialty_services[0],
}, token)
expect("create laboratory test", status, 201)
lab_tokens = []
for lab_number in (1, 2):
    lab_email = f"lab{lab_number}-{secrets.token_hex(8)}@example.invalid"
    lab_password = "Mc!" + secrets.token_urlsafe(24) + "9"
    status, _ = call("POST", "/api/v1/users", {
        "email": lab_email, "password": lab_password, "role": "LabTechnician", "departmentId": department["id"],
    }, token)
    expect(f"create lab technician {lab_number}", status, 201)
    status, lab_auth = call("POST", "/api/v1/auth/login", {"email": lab_email, "password": lab_password})
    expect(f"lab technician {lab_number} login", status, 200)
    lab_tokens.append(lab_auth["accessToken"])
status, lab_order = call("POST", "/api/v1/lab-orders", {
    "encounterId": encounter["id"], "testIds": [lab_test["id"]],
}, doctor_auth["accessToken"])
expect("doctor orders laboratory test", status, 201)
status, lab_detail = call("GET", f"/api/v1/lab-orders/{lab_order['id']}", token=doctor_auth["accessToken"])
expect("doctor reads laboratory order", status, 200)
lab_item = lab_detail["items"][0]["id"]
other_lab_email = f"lab-other-{secrets.token_hex(8)}@example.invalid"
other_lab_password = "Mc!" + secrets.token_urlsafe(24) + "9"
status, _ = call("POST", "/api/v1/users", {"email": other_lab_email, "password": other_lab_password, "role": "LabTechnician", "departmentId": other_department["id"]}, token)
expect("create cross-department lab technician", status, 201)
status, other_lab_auth = call("POST", "/api/v1/auth/login", {"email": other_lab_email, "password": other_lab_password})
expect("cross-department lab technician login", status, 200)
status, _ = call("GET", f"/api/v1/lab-orders/{lab_order['id']}", token=other_lab_auth["accessToken"])
expect("cross-department lab result hidden", status, 404)
status, _ = call("POST", f"/api/v1/lab-orders/{lab_order['id']}/items/{lab_item}/collect", {"sampleIdentifier": "SYN-CROSS-" + secrets.token_hex(8)}, other_lab_auth["accessToken"])
expect("cross-department lab processing forbidden", status, 403)
status, _ = call("POST", f"/api/v1/lab-orders/{lab_order['id']}/items/{lab_item}/collect", {
    "sampleIdentifier": "SYN-SAMPLE-" + secrets.token_hex(8),
}, lab_tokens[0])
expect("collect laboratory sample", status, 204)
status, _ = call("POST", f"/api/v1/lab-orders/{lab_order['id']}/process", {}, lab_tokens[0])
expect("start laboratory processing", status, 204)
status, _ = call("POST", f"/api/v1/lab-orders/{lab_order['id']}/items/{lab_item}/result", {
    "value": "Synthetic result",
}, lab_tokens[0])
expect("enter laboratory result", status, 204)
status, _ = call("POST", f"/api/v1/lab-orders/{lab_order['id']}/items/{lab_item}/verify", {}, lab_tokens[0])
expect("same technician cannot verify own result", status, 409)
status, _ = call("POST", f"/api/v1/lab-orders/{lab_order['id']}/items/{lab_item}/verify", {}, lab_tokens[1])
expect("second technician verifies result", status, 204)
status, _ = call("POST", f"/api/v1/lab-orders/{lab_order['id']}/complete", {}, lab_tokens[1])
expect("complete laboratory order", status, 204)
status, _ = call("POST", f"/api/v1/lab-orders/{lab_order['id']}/items/{lab_item}/amend", {
    "value": "Synthetic corrected result", "reason": "Synthetic transcription correction",
}, lab_tokens[1])
expect("append laboratory result amendment", status, 200)
status, imaging_service = call("POST", "/api/v1/imaging-services", {
    "code": "IMG" + suffix, "name": "Synthetic X-ray", "category": "XRay", "billingServiceId": specialty_services[1],
}, token)
expect("create imaging service", status, 201)
radiology_tokens = []
for radiology_number in (1, 2):
    radiology_email = f"radiology{radiology_number}-{secrets.token_hex(8)}@example.invalid"
    radiology_password = "Mc!" + secrets.token_urlsafe(24) + "9"
    status, _ = call("POST", "/api/v1/users", {
        "email": radiology_email, "password": radiology_password, "role": "Radiologist", "departmentId": department["id"],
    }, token)
    expect(f"create radiologist {radiology_number}", status, 201)
    status, radiology_auth = call("POST", "/api/v1/auth/login", {"email": radiology_email, "password": radiology_password})
    expect(f"radiologist {radiology_number} login", status, 200)
    radiology_tokens.append(radiology_auth["accessToken"])
status, imaging_order = call("POST", "/api/v1/imaging-orders", {
    "encounterId": encounter["id"], "serviceIds": [imaging_service["id"]],
}, doctor_auth["accessToken"])
expect("doctor orders imaging", status, 201)
other_radiology_email = f"rad-other-{secrets.token_hex(8)}@example.invalid"
other_radiology_password = "Mc!" + secrets.token_urlsafe(24) + "9"
status, _ = call("POST", "/api/v1/users", {"email": other_radiology_email, "password": other_radiology_password, "role": "Radiologist", "departmentId": other_department["id"]}, token)
expect("create cross-department radiologist", status, 201)
status, other_radiology_auth = call("POST", "/api/v1/auth/login", {"email": other_radiology_email, "password": other_radiology_password})
expect("cross-department radiologist login", status, 200)
status, _ = call("GET", f"/api/v1/imaging-orders/{imaging_order['id']}", token=other_radiology_auth["accessToken"])
expect("cross-department imaging report hidden", status, 404)
status, _ = call("POST", f"/api/v1/imaging-orders/{imaging_order['id']}/schedule", {"scheduledAt": (datetime.datetime.now(datetime.timezone.utc) + datetime.timedelta(minutes=10)).isoformat()}, other_radiology_auth["accessToken"])
expect("cross-department imaging processing forbidden", status, 403)
status, _ = call("POST", f"/api/v1/imaging-orders/{imaging_order['id']}/schedule", {
    "scheduledAt": (datetime.datetime.now(datetime.timezone.utc) + datetime.timedelta(minutes=10)).isoformat(),
}, radiology_tokens[0])
expect("schedule imaging", status, 204)
status, _ = call("POST", f"/api/v1/imaging-orders/{imaging_order['id']}/start", {}, radiology_tokens[0])
expect("start imaging", status, 204)
status, imaging_report = call("POST", f"/api/v1/imaging-orders/{imaging_order['id']}/report", {
    "findings": "Synthetic imaging findings", "conclusion": "Synthetic imaging conclusion",
}, radiology_tokens[0])
expect("enter imaging report", status, 201)
status, attachment = call("POST", f"/api/v1/imaging-orders/{imaging_order['id']}/attachments", {
    "fileName": "synthetic-report.pdf", "contentType": "application/pdf",
    "base64Content": base64.b64encode(b"%PDF-1.4\nSynthetic test file\n").decode(),
}, radiology_tokens[0])
expect("upload imaging attachment", status, 201)
status, _ = call("POST", f"/api/v1/imaging-orders/{imaging_order['id']}/verify", {}, radiology_tokens[0])
expect("same radiologist cannot verify own report", status, 409)
status, _ = call("POST", f"/api/v1/imaging-orders/{imaging_order['id']}/verify", {}, radiology_tokens[1])
expect("second radiologist verifies report", status, 204)
status, _ = call("POST", f"/api/v1/imaging-orders/{imaging_order['id']}/complete", {}, radiology_tokens[1])
expect("complete imaging order", status, 204)
status, _ = call("POST", f"/api/v1/imaging-orders/{imaging_order['id']}/amend", {
    "findings": "Synthetic corrected findings", "conclusion": "Synthetic corrected conclusion",
    "reason": "Synthetic report correction",
}, radiology_tokens[1])
expect("append imaging amendment", status, 200)
status, _ = call("GET", f"/api/v1/imaging-orders/{imaging_order['id']}", token=doctor_auth["accessToken"])
expect("assigned doctor reads imaging report", status, 200)
status, _ = call("GET", f"/api/v1/imaging-orders/{imaging_order['id']}/attachments/{attachment['id']}", token=doctor_auth["accessToken"])
expect("assigned doctor downloads imaging attachment", status, 200)
status, _ = call("GET", f"/api/v1/imaging-orders/{imaging_order['id']}/attachments/{attachment['id']}", token=other_auth["accessToken"])
expect("unrelated staff cannot download imaging attachment", status, 403)
status, billable_service = call("POST", "/api/v1/services", {
    "code": "S" + suffix, "name": "Synthetic examination fee",
}, token)
expect("create billable service", status, 201)
status, _ = call("POST", f"/api/v1/services/{billable_service['id']}/prices", {
    "amount": 100000, "effectiveFrom": (datetime.datetime.now(datetime.timezone.utc) - datetime.timedelta(days=1)).isoformat(), "effectiveTo": None,
}, token)
expect("price billable service", status, 201)
accountant_email = f"accountant-{secrets.token_hex(8)}@example.invalid"
accountant_password = "Mc!" + secrets.token_urlsafe(24) + "9"
status, _ = call("POST", "/api/v1/users", {
    "email": accountant_email, "password": accountant_password, "role": "Accountant", "departmentId": department["id"],
}, token)
expect("create accountant account", status, 201)
status, accountant_auth = call("POST", "/api/v1/auth/login", {"email": accountant_email, "password": accountant_password})
expect("accountant login", status, 200)
status, medicine = call("POST", "/api/v1/medicines", {
    "code": "M" + suffix, "name": "Synthetic oral medicine", "unit": "tablet", "category": "Demo", "reorderLevel": 5,
}, token)
expect("create medicine", status, 201)
status, _ = call("POST", f"/api/v1/medicines/{medicine['id']}/prices", {
    "amount": 1000, "effectiveFrom": (datetime.datetime.now(datetime.timezone.utc) - datetime.timedelta(days=1)).isoformat(), "effectiveTo": None,
}, token)
expect("price medicine", status, 201)
status, batch = call("POST", "/api/v1/medicine-batches", {
    "medicineId": medicine["id"], "batchNumber": "B" + suffix,
    "expiresOn": (datetime.date.today() + datetime.timedelta(days=365)).isoformat(),
}, token)
expect("create medicine batch", status, 201)
status, _ = call("POST", f"/api/v1/medicine-batches/{batch['id']}/stock", {
    "quantity": 20, "reference": "synthetic receipt " + suffix,
}, token)
expect("receive medicine stock", status, 200)
status, prescription = call("POST", "/api/v1/prescriptions", {
    "encounterId": encounter["id"], "items": [{
        "medicineId": medicine["id"], "dose": "Synthetic 1 tablet", "route": "oral",
        "frequency": "once daily", "durationDays": 5, "quantity": 5,
    }],
}, doctor_auth["accessToken"])
expect("create prescription", status, 201)
status, _ = call("POST", f"/api/v1/prescriptions/{prescription['id']}/sign", {}, doctor_auth["accessToken"])
expect("sign prescription", status, 204)
status, prescription_detail = call("GET", f"/api/v1/prescriptions/{prescription['id']}", token=doctor_auth["accessToken"])
expect("read prescription", status, 200)
status, invoice = call("POST", "/api/v1/invoices", {
    "encounterId": encounter["id"], "services": [{"serviceId": billable_service["id"], "quantity": 1}],
}, accountant_auth["accessToken"])
expect("create invoice", status, 201)
other_accountant_email = f"accountant-other-{secrets.token_hex(8)}@example.invalid"
other_accountant_password = "Mc!" + secrets.token_urlsafe(24) + "9"
status, _ = call("POST", "/api/v1/users", {"email": other_accountant_email, "password": other_accountant_password, "role": "Accountant", "departmentId": other_department["id"]}, token)
expect("create cross-department accountant", status, 201)
status, other_accountant_auth = call("POST", "/api/v1/auth/login", {"email": other_accountant_email, "password": other_accountant_password})
expect("cross-department accountant login", status, 200)
status, _ = call("GET", f"/api/v1/invoices/{invoice['id']}", token=other_accountant_auth["accessToken"])
expect("cross-department invoice hidden", status, 404)
status, _ = call("POST", f"/api/v1/invoices/{invoice['id']}/payments", {"amount": 1000, "method": "Cash", "idempotencyKey": "SYN-CROSS-" + secrets.token_hex(12)}, other_accountant_auth["accessToken"])
expect("cross-department payment hidden", status, 404)
amendment_input = {"quantity": 6, "reason": "Synthetic quantity correction", "idempotencyKey": "SYN-AMEND-" + secrets.token_hex(12)}
status, amendment = call("POST", f"/api/v1/prescriptions/{prescription['id']}/items/{prescription_detail['items'][0]['id']}/amend", amendment_input, doctor_auth["accessToken"])
expect("increase billed prescription quantity", status, 200)
status, replay = call("POST", f"/api/v1/prescriptions/{prescription['id']}/items/{prescription_detail['items'][0]['id']}/amend", amendment_input, doctor_auth["accessToken"])
expect("idempotent prescription amendment", status, 200)
if replay["id"] != amendment["id"]:
    raise AssertionError("Amendment replay created a second record")
status, _ = call("POST", f"/api/v1/prescriptions/{prescription['id']}/items/{prescription_detail['items'][0]['id']}/amend", {"quantity": 5, "reason": "Synthetic return to original quantity", "idempotencyKey": "SYN-AMEND-" + secrets.token_hex(12)}, doctor_auth["accessToken"])
expect("decrease billed prescription quantity", status, 200)
status, amendments = call("GET", f"/api/v1/prescriptions/{prescription['id']}/items/{prescription_detail['items'][0]['id']}/amendments", token=doctor_auth["accessToken"])
expect("read prescription amendment history", status, 200)
if len(amendments) != 2:
    raise AssertionError("Expected two immutable quantity amendments")
payment_input = {"amount": 40000, "method": "Cash", "idempotencyKey": "SYN-PAY-" + secrets.token_hex(12)}
status, payment = call("POST", f"/api/v1/invoices/{invoice['id']}/payments", payment_input, accountant_auth["accessToken"])
expect("partial invoice payment", status, 200)
status, payment_replay = call("POST", f"/api/v1/invoices/{invoice['id']}/payments", payment_input, accountant_auth["accessToken"])
expect("idempotent payment replay", status, 200)
if payment_replay["id"] != payment["id"]:
    raise AssertionError("Payment replay created a second transaction")
status, _ = call("POST", f"/api/v1/invoices/{invoice['id']}/payments", {
    "amount": 120000, "method": "Cash", "idempotencyKey": "SYN-PAY-" + secrets.token_hex(12),
}, accountant_auth["accessToken"])
expect("reject overpayment", status, 409)
status, invoice_detail = call("GET", f"/api/v1/invoices/{invoice['id']}", token=accountant_auth["accessToken"])
expect("read partial invoice", status, 200)
if invoice_detail["invoice"]["outstanding"] != 115000 or len(invoice_detail["items"]) != 3 or len(invoice_detail["medicineItems"]) != 1:
    raise AssertionError("Outstanding balance is incorrect")
medicine_line = invoice_detail["medicineItems"][0]
if medicine_line["quantity"] != 5 or medicine_line["unitPrice"] != 1000:
    raise AssertionError("Medicine price or quantity snapshot is incorrect")
status, _ = call("POST", "/api/v1/invoices", {
    "encounterId": encounter["id"], "services": [{"serviceId": billable_service["id"], "quantity": 1}],
}, accountant_auth["accessToken"])
expect("reject duplicate medicine billing invoice", status, 409)
adjustment_input = {"kind": "Debit", "amount": 2000, "reason": "Synthetic billing correction", "idempotencyKey": "SYN-ADJ-" + secrets.token_hex(12), "serviceItemId": None, "medicineItemId": medicine_line["id"]}
status, adjustment = call("POST", f"/api/v1/invoices/{invoice['id']}/adjustments", adjustment_input, accountant_auth["accessToken"])
expect("debit medicine invoice adjustment", status, 200)
status, replay = call("POST", f"/api/v1/invoices/{invoice['id']}/adjustments", adjustment_input, accountant_auth["accessToken"])
expect("idempotent invoice adjustment", status, 200)
if replay["id"] != adjustment["id"]:
    raise AssertionError("Adjustment replay created a second row")
status, _ = call("POST", f"/api/v1/invoices/{invoice['id']}/adjustments", {**adjustment_input, "kind": "Credit", "idempotencyKey": "SYN-ADJ-" + secrets.token_hex(12), "amount": 200000}, accountant_auth["accessToken"])
expect("reject excessive credit", status, 409)
status, _ = call("POST", f"/api/v1/invoices/{invoice['id']}/adjustments", {**adjustment_input, "kind": "Credit", "idempotencyKey": "SYN-ADJ-" + secrets.token_hex(12), "amount": 8000}, accountant_auth["accessToken"])
expect("reject medicine-item credit above its net charge", status, 409)
status, invoice_detail = call("GET", f"/api/v1/invoices/{invoice['id']}", token=accountant_auth["accessToken"])
expect("read adjusted invoice", status, 200)
if invoice_detail["invoice"]["outstanding"] != 117000:
    raise AssertionError("Adjusted outstanding balance is incorrect")
reversal_input = {"reason": "Synthetic payment correction", "idempotencyKey": "SYN-REV-" + secrets.token_hex(12)}
status, payment_reversal = call("POST", f"/api/v1/payments/{payment['id']}/reverse", reversal_input, accountant_auth["accessToken"])
expect("reverse payment with refund record", status, 200)
status, replay = call("POST", f"/api/v1/payments/{payment['id']}/reverse", reversal_input, accountant_auth["accessToken"])
expect("idempotent payment reversal", status, 200)
if replay["id"] != payment_reversal["id"]:
    raise AssertionError("Payment reversal replay created a second refund")
status, _ = call("POST", f"/api/v1/payments/{payment['id']}/reverse", {**reversal_input, "idempotencyKey": "SYN-REV-" + secrets.token_hex(12)}, accountant_auth["accessToken"])
expect("reject duplicate payment reversal", status, 409)
status, invoice_detail = call("GET", f"/api/v1/invoices/{invoice['id']}", token=accountant_auth["accessToken"])
expect("read invoice after payment reversal", status, 200)
if invoice_detail["invoice"]["outstanding"] != 157000 or invoice_detail["invoice"]["refunded"] != 40000:
    raise AssertionError("Payment reversal balance is incorrect")
pharmacist_email = f"pharmacist-{secrets.token_hex(8)}@example.invalid"
pharmacist_password = "Mc!" + secrets.token_urlsafe(24) + "9"
status, _ = call("POST", "/api/v1/users", {
    "email": pharmacist_email, "password": pharmacist_password, "role": "Pharmacist", "departmentId": department["id"],
}, token)
expect("create pharmacist account", status, 201)
status, pharmacist_auth = call("POST", "/api/v1/auth/login", {"email": pharmacist_email, "password": pharmacist_password})
expect("pharmacist login", status, 200)
status, _ = call("POST", f"/api/v1/invoices/{invoice['id']}/adjustments", {**adjustment_input, "idempotencyKey": "SYN-ADJ-" + secrets.token_hex(12)}, pharmacist_auth["accessToken"])
expect("pharmacist financial adjustment forbidden", status, 403)
status, _ = call("POST", f"/api/v1/medicines/{medicine['id']}/prices", {"amount": 2000, "effectiveFrom": datetime.datetime.now(datetime.timezone.utc).isoformat(), "effectiveTo": None}, accountant_auth["accessToken"])
expect("accountant medicine price modification forbidden", status, 403)
dispense_input = {"itemId": prescription_detail["items"][0]["id"], "quantity": 5, "idempotencyKey": "SYN-" + secrets.token_hex(12)}
status, _ = call("POST", f"/api/v1/prescriptions/{prescription['id']}/dispense", dispense_input, pharmacist_auth["accessToken"])
expect("dispense medicine", status, 200)
status, _ = call("POST", f"/api/v1/prescriptions/{prescription['id']}/dispense", dispense_input, pharmacist_auth["accessToken"])
expect("idempotent dispense replay", status, 200)
status, batch_detail = call("GET", f"/api/v1/medicine-batches/{batch['id']}", token=pharmacist_auth["accessToken"])
expect("read remaining stock", status, 200)
if batch_detail["quantityOnHand"] != 15:
    raise AssertionError("Dispense did not deduct exactly five units")
status, dispensations = call("GET", f"/api/v1/prescriptions/{prescription['id']}/dispensations", token=pharmacist_auth["accessToken"])
expect("read dispensing history", status, 200)
if len(dispensations) != 1:
    raise AssertionError("Expected one batch allocation")
record_id = dispensations[0]["id"]
status, _ = call("POST", f"/api/v1/dispensing-records/{record_id}/reverse", {
    "reason": "Synthetic dispensing correction",
}, pharmacist_auth["accessToken"])
expect("reverse medicine dispense", status, 201)
status, _ = call("POST", f"/api/v1/dispensing-records/{record_id}/reverse", {
    "reason": "Synthetic duplicate correction",
}, pharmacist_auth["accessToken"])
expect("reject duplicate dispense reversal", status, 409)
status, restored_batch = call("GET", f"/api/v1/medicine-batches/{batch['id']}", token=pharmacist_auth["accessToken"])
expect("read restored stock", status, 200)
if restored_batch["quantityOnHand"] != 20:
    raise AssertionError("Reversal did not restore stock exactly once")
cancellation_input = {"reason": "Synthetic prescription correction", "idempotencyKey": "SYN-CANCEL-" + secrets.token_hex(12)}
status, cancellation = call("POST", f"/api/v1/prescriptions/{prescription['id']}/cancel", cancellation_input, doctor_auth["accessToken"])
expect("cancel billed prescription after stock reversal", status, 200)
status, cancellation_replay = call("POST", f"/api/v1/prescriptions/{prescription['id']}/cancel", cancellation_input, doctor_auth["accessToken"])
expect("idempotent prescription cancellation", status, 200)
if cancellation_replay["id"] != cancellation["id"]:
    raise AssertionError("Cancellation replay created another record")
status, _ = call("POST", f"/api/v1/prescriptions/{prescription['id']}/cancel", {**cancellation_input, "idempotencyKey": "SYN-CANCEL-" + secrets.token_hex(12)}, doctor_auth["accessToken"])
expect("reject duplicate prescription cancellation", status, 409)
status, corrected_invoice = call("GET", f"/api/v1/invoices/{invoice['id']}", token=accountant_auth["accessToken"])
expect("read invoice after medicine credit", status, 200)
if corrected_invoice["invoice"]["total"] != 150000 or corrected_invoice["invoice"]["outstanding"] != 150000:
    raise AssertionError("Billed prescription cancellation did not credit the medicine charge")
status, transactions = call("GET", f"/api/v1/invoices/{invoice['id']}/transactions", token=accountant_auth["accessToken"])
expect("read financial adjustment history", status, 200)
if len(transactions["adjustments"]) != 4:
    raise AssertionError("Expected two quantity amendments, manual debit and cancellation credit history")
status, _ = call("POST", f"/api/v1/encounters/{encounter['id']}/ready-for-discharge", {}, token)
expect("reject unsigned discharge", status, 409)
status, _ = call("POST", f"/api/v1/encounters/{encounter['id']}/vital-signs", {
    "systolicMmHg": 120, "diastolicMmHg": 80, "heartRatePerMinute": 72,
    "temperatureCelsius": 37.0, "oxygenSaturationPercent": 98,
}, other_nurse_auth["accessToken"])
expect("cross-department nurse vitals forbidden", status, 403)
status, _ = call("POST", f"/api/v1/encounters/{encounter['id']}/vital-signs", {
    "systolicMmHg": 120, "diastolicMmHg": 80, "heartRatePerMinute": 72,
    "temperatureCelsius": 37.0, "oxygenSaturationPercent": 98,
}, nurse_auth["accessToken"])
expect("record vital signs", status, 201)
status, _ = call("POST", f"/api/v1/encounters/{encounter['id']}/allergies", {
    "substance": "Synthetic penicillin", "reaction": "Synthetic rash", "severity": "Mild",
}, doctor_auth["accessToken"])
expect("record allergy", status, 201)
status, allergies = call("GET", f"/api/v1/encounters/{encounter['id']}/allergies", token=doctor_auth["accessToken"])
expect("read patient allergies", status, 200)
if not any(item["substance"] == "Synthetic penicillin" for item in allergies):
    raise AssertionError("Allergy missing from clinical history")
status, record = call("POST", f"/api/v1/encounters/{encounter['id']}/medical-records", {
    "symptoms": "Synthetic fever", "history": "Synthetic history", "examination": "Synthetic examination",
    "treatmentNotes": "Synthetic treatment notes",
}, doctor_auth["accessToken"])
expect("create medical record", status, 201)
status, _ = call("POST", f"/api/v1/encounters/{encounter['id']}/diagnoses", {
    "icd10Code": "R50.9", "note": "Synthetic diagnosis",
}, doctor_auth["accessToken"])
expect("add diagnosis", status, 201)
status, _ = call("POST", f"/api/v1/medical-records/{record['id']}/sign", {}, doctor_auth["accessToken"])
expect("sign medical record", status, 204)
status, _ = call("PUT", f"/api/v1/medical-records/{record['id']}", {
    "symptoms": "Altered", "history": "", "examination": "Altered", "treatmentNotes": "",
}, doctor_auth["accessToken"])
expect("reject signed record overwrite", status, 409)
status, _ = call("POST", f"/api/v1/medical-records/{record['id']}/amend", {
    "reason": "Synthetic correction", "symptoms": "Synthetic amended fever", "history": "Synthetic history",
    "examination": "Synthetic amended examination", "treatmentNotes": "Synthetic treatment notes",
}, doctor_auth["accessToken"])
expect("append record amendment", status, 200)
status, versions = call("GET", f"/api/v1/medical-records/{record['id']}/versions", token=doctor_auth["accessToken"])
expect("read record versions", status, 200)
if len(versions) != 1 or versions[0]["versionNumber"] != 2:
    raise AssertionError("Medical record amendment missing")
status, _ = call("POST", f"/api/v1/encounters/{encounter['id']}/ready-for-discharge", {}, token)
expect("ready for discharge", status, 200)
status, _ = call("POST", f"/api/v1/encounters/{encounter['id']}/complete", {}, token)
expect("complete encounter", status, 200)
status, completed = call("GET", f"/api/v1/appointments/{appointment['id']}", token=token)
expect("completed appointment detail", status, 200)
if completed["status"] not in ("Completed", 4):
    raise AssertionError(f"Encounter completion did not complete appointment: {completed['status']!r}")
status, walk_in = call("POST", "/api/v1/encounters", {
    "patientId": patient["id"], "departmentId": department["id"], "doctorProfileId": None,
}, token)
expect("walk-in encounter", status, 201)
if walk_in["queueNumber"] <= encounter["queueNumber"]:
    raise AssertionError("Walk-in queue number did not advance")
status, overview = call("GET", "/api/v1/reports/overview", token=token)
expect("hospital overview", status, 200)
if overview["billed"] < 100000 or overview["collected"] < 40000:
    raise AssertionError("Overview totals omit synthetic billing activity")
report_day = datetime.date.today().isoformat()
status, revenue = call("GET", f"/api/v1/reports/revenue?from={report_day}&to={report_day}", token=token)
expect("revenue report", status, 200)
if revenue["billed"] < 100000 or revenue["collected"] < 40000:
    raise AssertionError("Revenue report omits synthetic billing activity")
status, _ = call("GET", f"/api/v1/reports/export?from={report_day}&to={report_day}", token=accountant_auth["accessToken"])
expect("accountant report export forbidden", status, 403)
status, _ = call("GET", f"/api/v1/reports/export?from={report_day}&to={report_day}", token=token)
expect("Excel revenue export", status, 200)
it_email = f"itsupport-{secrets.token_hex(8)}@example.invalid"
it_password = "Mc!" + secrets.token_urlsafe(24) + "9"
status, it_user = call("POST", "/api/v1/users", {
    "email": it_email, "password": it_password, "role": "ITSupport", "departmentId": department["id"],
}, token)
expect("create IT support account", status, 201)
status, it_auth = call("POST", "/api/v1/auth/login", {"email": it_email, "password": it_password})
expect("IT support login", status, 200)
status, ticket = call("POST", "/api/v1/support-tickets", {
    "category": "Synthetic workstation", "title": "Synthetic printer issue",
    "description": "Synthetic device cannot print", "priority": "Normal",
}, doctor_auth["accessToken"])
expect("doctor creates helpdesk ticket", status, 201)
status, _ = call("GET", f"/api/v1/support-tickets/{ticket['id']}", token=pharmacist_auth["accessToken"])
expect("unrelated staff ticket hidden", status, 404)
status, _ = call("POST", f"/api/v1/support-tickets/{ticket['id']}/assign", {
    "staffId": it_user["id"],
}, it_auth["accessToken"])
expect("assign helpdesk ticket", status, 204)
status, _ = call("POST", f"/api/v1/support-tickets/{ticket['id']}/start", {}, it_auth["accessToken"])
expect("start helpdesk work", status, 204)
status, _ = call("POST", f"/api/v1/support-tickets/{ticket['id']}/resolve", {
    "resolution": "Synthetic printer fixed",
}, it_auth["accessToken"])
expect("resolve helpdesk ticket", status, 204)
status, _ = call("POST", f"/api/v1/support-tickets/{ticket['id']}/close", {}, doctor_auth["accessToken"])
expect("requester closes helpdesk ticket", status, 204)
status, _ = call("GET", "/api/v1/audit-logs?size=10", token=it_auth["accessToken"])
expect("IT staff audit access forbidden", status, 403)
status, audit_page = call("GET", "/api/v1/audit-logs?size=10", token=token)
expect("administrator audit log read", status, 200)
if not audit_page["items"]:
    raise AssertionError("Audit log page is empty")
status, doctor_notifications = call("GET", "/api/v1/notifications?size=100", token=doctor_auth["accessToken"])
expect("doctor reads own notifications", status, 200)
notification_kinds = {item["kind"] for item in doctor_notifications["items"]}
if not {"AppointmentScheduled", "QueueCheckIn", "LabResultVerified", "ImagingReportVerified"}.issubset(notification_kinds):
    raise AssertionError(f"Expected workflow notifications missing: {notification_kinds}")
status, _ = call("GET", f"/api/v1/notifications/{doctor_notifications['items'][0]['id']}/read", token=it_auth["accessToken"])
expect("notification read action is POST only", status, 405)
status, _ = call("POST", f"/api/v1/notifications/{doctor_notifications['items'][0]['id']}/read", {}, it_auth["accessToken"])
expect("other user cannot mark notification read", status, 404)
status, _ = call("POST", f"/api/v1/notifications/{doctor_notifications['items'][0]['id']}/read", {}, doctor_auth["accessToken"])
expect("doctor marks own notification read", status, 204)
status, unread = call("GET", "/api/v1/notifications/unread-count", token=doctor_auth["accessToken"])
expect("doctor unread notification count", status, 200)
status, _ = call("POST", "/api/v1/notifications/read-all", {}, doctor_auth["accessToken"])
expect("doctor marks all notifications read", status, 200)
status, after = call("GET", "/api/v1/notifications/unread-count", token=doctor_auth["accessToken"])
expect("doctor unread count after read-all", status, 200)
if after["count"] != 0:
    raise AssertionError("Unread notifications remain after read-all")
status, _ = call("POST", "/hubs/notifications/negotiate?negotiateVersion=1", {})
expect("anonymous notification hub forbidden", status, 401)
status, _ = call("POST", "/hubs/notifications/negotiate?negotiateVersion=1", {}, doctor_auth["accessToken"])
expect("doctor notification hub negotiation", status, 200)
