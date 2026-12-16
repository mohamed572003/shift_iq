# ShiftIQ | Week 6 Backend API inventory
**Mohamed Gamal · 15 December 2026 · Draft for Wednesday review**

Scope: company management and rules, login, user and employee administration. Reviewed against [main at 7bb4139](https://github.com/mohamed572003/shift_iq/tree/7bb4139). Attendance is referenced only at the integration boundary. All 21 routes listed below are present in source. **No Week 6 runtime pass is claimed.** “Prior” means a response was observed in earlier local Swagger tests. “Pending” means this operation still needs an individual result. Repeat on the merged build before sign-off.

## Integration issue W6-01 · Conditional 404

[Program.cs](https://github.com/mohamed572003/shift_iq/blob/7bb4139/Program.cs#L231-L300) restricts routes when FrontendIntegration:Enabled is true. Login is allowed. All 20 protected routes below return 404 ENDPOINT_NOT_AVAILABLE before controller authorization in that mode. Swagger is also disabled. The configured frontend origin is http://localhost:5173. The active setting on the demo machine is unknown.

**Reproduce in Development** with the same valid owner token, compare GET /api/companies/{ownId}/attendance-rules with the flag off and on. Record both results. Confirm required dashboard paths with the frontend team. Permit the agreed methods and typed paths explicitly, preserve controller authorization and the existing default deny. Recheck CORS preflight, authorized reads, unauthorized requests and cross-company denials with the flag on. A successful Swagger run with the flag off does not close this issue.

## Conventions

Use JSON and Authorization: Bearer <token> except for login. IDs in paths are integers. 204 has no body. Protected calls may return 401 for invalid or stale credentials and 403 for insufficient permissions. An inaccessible record can return 404. The global Admin is exempt from the active-company check. Non-admin users require an active company. Existing tokens are checked against current user status, company and role.

### [Companies](https://github.com/mohamed572003/shift_iq/blob/7bb4139/Controllers/CompaniesController.cs) · 9 routes

A = Admin across companies. C = CompanyAdmin within their own company. O = C whose userId equals that company’s ownerUserId. HR, Manager and Employee have no access here.

| Function | Method and path | Access | Input | Success | Test evidence |
|---|---|---|---|---|---|
| List visible companies | GET /api/companies | A, C | None | 200 Company[] | Prior 200 before working-days change |
| Company detail | GET /api/companies/{id} | A, C | id | 200 Company | Pending |
| Create company and owner together | POST /api/companies | A | name, ownerFullName, ownerEmail, ownerPassword | 201 Company without createdAt, Location header | Prior 201 before working-days change |
| Rename | PUT /api/companies/{id} | A | id, name | 204 | Prior rename and audit |
| Suspend or reactivate | PATCH /api/companies/{id}/status | A | id, status Active or Suspended | 204 | Prior both states and rejected login |
| Assign owner | PATCH /api/companies/{id}/owner | A | id, ownerUserId | 204 | Prior same ID only. Real transfer pending |
| Read rules | GET /api/companies/{id}/attendance-rules | A, C | id | 200 Rules with companyId | Prior 200 |
| Replace rules | PUT /api/companies/{id}/attendance-rules | A, O | id, Rules | 204 | Prior 204, read-back 200, invalid days 400 |
| Read company audit history | GET /api/companies/{id}/audit-logs | A, O | id | 200 Audit[] | Prior 200 incl. old/new working days |

Company = companyId, name, status, createdAt, ownerUserId (nullable on older companies), plus the four rule fields. New owners receive CompanyAdmin. Names up to 200 characters, email up to 320, owner password at least 8 characters and at most 72 UTF-8 bytes. Duplicate company name or owner email returns 409. Owner assignment requires an active CompanyAdmin in the same company. A non-owner C cannot update rules or read logs (403). A foreign company ID is scoped out (404).

**Rules PUT example**

~~~json
{
  "gracePeriodMinutes": 15,
  "geofenceRadiusMeters": 100,
  "maxGpsAccuracyMeters": 100,
  "workingDays": [0, 1, 2, 3, 4]
}
~~~

Send all three numbers. Omitted numeric fields default to 15, 100 and 100 respectively and can overwrite existing settings. Grace is an integer from 0 to 120 minutes. Radius is 1–10000 m and accuracy is 1–1000 m. Working days are unique integers from Sunday 0 through Saturday 6. Omitted or null days preserve the previous selection. Empty, repeated or out-of-range days return 400.

Audit = auditLogId, userId, userName, action, entityType, entityId, details, createdAt. Up to 100 newest company events. Details is a JSON-encoded string. Expected actions are CreateCompany, UpdateCompany, UpdateCompanyStatus, AssignCompanyOwner and UpdateAttendanceRules. This endpoint filters EntityType to Company. It does not establish audit coverage for user or employee changes.

### [Login](https://github.com/mohamed572003/shift_iq/blob/7bb4139/Controllers/AuthController.cs) and [users](https://github.com/mohamed572003/shift_iq/blob/7bb4139/Controllers/UsersController.cs) · 7 routes

Read scope R = Admin all, CompanyAdmin own company excluding global admins, HR own employees only. Write scope W = Admin manages CompanyAdmin, CompanyAdmin manages HR/Manager/Employee in its company, HR manages employees in its company. Manager and Employee have no user-management access.

| Function | Method and path | Access | Input | Success | Test evidence |
|---|---|---|---|---|---|
| Sign in | POST /api/Auth/login | Public | email, password | 200 token, tokenType, expiresAt, user | Prior login and suspended-company 401 |
| List users | GET /api/Users | R | None | 200 User[] | Prior scoped list |
| User detail | GET /api/Users/{id} | R | id | 200 User | Pending |
| Create account | POST /api/Users | W | fullName, email, password, companyId, roleId | 201 User | Prior 201 |
| Edit profile | PUT /api/Users/{id} | W | id, fullName, email | 204 | Pending |
| Change role | PATCH /api/Users/{id}/role | Admin or CompanyAdmin within W | id, roleId | 204 | Pending |
| Activate or disable | PATCH /api/Users/{id}/status | W | id, status Active or Inactive | 204 | Prior 204 and old-token 401 |

User = userId, fullName, email, companyId, roleId, roleName, status. Login user omits roleName and status. Non-admin creation uses the JWT company. Invalid roles can return 400, forbidden target roles 403, duplicate email 409. Users cannot change their own role or status. Transfer ownership before disabling an owner. No audit writes were identified in the reviewed UsersController. Confirm audit scope for role and status changes.

### [Employees](https://github.com/mohamed572003/shift_iq/blob/7bb4139/Controllers/EmployeesController.cs) · 5 routes

E = Admin across companies, CompanyAdmin and HR within their own company. The [service](https://github.com/mohamed572003/shift_iq/blob/7bb4139/Services/EmployeeService.cs) scopes both the linked user and department’s branch. Manager and Employee cannot access this controller.

| Function | Method and path | Access | Input | Success | Test evidence |
|---|---|---|---|---|---|
| List employees | GET /api/Employees | E | None | 200 Employee[] | Prior 200 |
| Employee detail | GET /api/Employees/{id} | E | id | 200 Employee | Pending |
| Create employee | POST /api/Employees | E | Fields plus userId | 201 Employee | Prior 201 |
| Update employee | PUT /api/Employees/{id} | E | id, Fields | 204 | Pending |
| Deactivate employee | DELETE /api/Employees/{id} | E | id | 204 | Pending |

Fields = departmentId, employeeNumber, jobTitle, status (Active or Inactive), hiredOn (ISO date). Employee = Fields plus userId and employeeId. The linked user must be HR, Manager or Employee. A department from another company is invalid. Delete preserves the employee record and sets its status to Inactive.

## Friday acceptance tests · All pending on Week 6 build

Use isolated test data. Record build SHA, environment, account role, before/after settings, HTTP status and actual response. Never attach credentials, bearer tokens or Swagger Curl output. Restore original settings after the run.

1. **Radius** — Use an active employee, an effective assignment during its shift, and the team’s Development device/QR fixture. Hold branch, coordinates (~150 m away) and accuracy (e.g. 10 m) constant. With company radius 100 m expect 400 OUTSIDE_GEOFENCE. Change only radius to 200 m and retry the rejected attempt. Expect 200 and a persisted attendance record. Keep branch radius unchanged.
2. **Grace** — Use two comparable employees with separate unused assignments for the same shift. At 18–19 minutes after start, use 15 minutes grace for the first (Late), then 25 minutes for the second (On Time). Keep shift grace fixed. Compare actual timestamps. Exactly at the grace cutoff is On Time. Duplicate check-in can produce 409 and cannot prove the rule.
3. **Accuracy and workdays** — With a 100 m accuracy limit, reported 110 m should return 400 LOW_ACCURACY. Verify a non-working date is skipped in absence and streak calculations. Do not infer a blanket check-in ban from a rest day.
4. **Isolation** — Capture company B rules with B’s owner. Update A as A’s owner. Verify B unchanged. As A’s owner request B rules, update B rules with a valid body and request B logs. Expect 404 each and no mutation. Verify non-owner CompanyAdmin can read own rules but receives 403 for PUT and logs. HR, Manager and Employee should get 403 for company routes. Missing token should yield 401. Use normal Development mode first to avoid confusing integration-mode 404s.
5. **Ownership and audit** — Transfer an isolated test company to a second active CompanyAdmin in the same company. Confirm previous owner loses owner-only rights and the new owner gains them. Verify old/new IDs, actor and UTC time. Repeat for the five company actions. Denied requests must not appear as successful writes. Restore the original owner.
6. **Suspension** — With a disposable company, verify both new login and a previously issued non-admin token fail while suspended. Reactivate with Admin. Recheck access.

**Boundary evidence** — [Check-in](https://github.com/mohamed572003/shift_iq/blob/7bb4139/Controllers/AttendanceController.cs#L186-L484) is Development-only. It reads active-company rules by branch company ID, checks accuracy and distance, then compares local time with shift start plus company grace. [Absence](https://github.com/mohamed572003/shift_iq/blob/7bb4139/Services/AttendanceAbsenceService.cs) and [streak](https://github.com/mohamed572003/shift_iq/blob/7bb4139/Services/AttendanceStreakService.cs) use IsWorkingDay. These are source findings, pending runtime confirmation.
