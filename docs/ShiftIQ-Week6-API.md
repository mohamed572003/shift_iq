# ShiftIQ | Week 6 Backend API inventory
**Mohamed Gamal · Company management & system rules · 16 December 2026**

## Verification

[GitHub Actions run](https://github.com/mohamed572003/shift_iq/actions/runs/49905798679) · [Test source](https://github.com/mohamed572003/shift_iq/blob/0e9cf08/tests/CompanyRules/Smoke.cs.txt) · [Workflow](https://github.com/mohamed572003/shift_iq/blob/0e9cf08/.github/workflows/company-rules.yml)

21 implemented routes, each exercised via HTTP against ASP.NET Core in Development using isolated SQL Server LocalDB. The run includes 106 assertions, counting repeated calls and database checks. The company tests run with frontend integration enabled. User and employee administration tests run in a second development process with integration disabled. These checks do not establish dashboard rendering or production readiness.

## W6-01 · Company routes in frontend integration mode

[Program.cs change](https://github.com/mohamed572003/shift_iq/commit/2880f43) adds the nine company method/path combinations to the existing allowlist. Use positive integer IDs and the paths below without trailing slashes. JWT, role and ownership checks still apply. The PUT preflight succeeded for http://localhost:5173. Unknown paths and unsupported methods remain blocked. Swagger is disabled in this mode.

**Open for frontend matching** — With FrontendIntegration:Enabled set to true, GET /api/Users and GET /api/Employees return 404 ENDPOINT_NOT_AVAILABLE even with an Admin token. All management routes in those two controllers remain outside this allowlist. Compare actual dashboard requirements before changing their availability. Login is accessible in both modes.

## Conventions

Use JSON and Authorization: Bearer <token> except for login. IDs in paths are integers. 204 has no body. Protected calls may return 401 for invalid or stale credentials and 403 for insufficient permissions. An inaccessible record can return 404. The global Admin is exempt from the active-company check. Non-admin users require an active company. Existing tokens are checked against current user status, company and role.

### [Companies](https://github.com/mohamed572003/shift_iq/blob/7bb4139/Controllers/CompaniesController.cs) · 9 routes

A = Admin across companies. C = CompanyAdmin within their own company. O = C whose userId equals that company’s ownerUserId. HR, Manager and Employee have no access here.

| Function | Method and path | Access | Input | Success | Test evidence |
|---|---|---|---|---|---|
| List visible companies | GET /api/companies | A, C | None | 200 Company[] | Pass · 200 owner sees own company only |
| Company detail | GET /api/companies/{id} | A, C | id | 200 Company | Pass · 200 own, 404 foreign |
| Create company and owner together | POST /api/companies | A | name, ownerFullName, ownerEmail, ownerPassword | 201 Company without createdAt, Location header | Pass · 201 for two companies |
| Rename | PUT /api/companies/{id} | A | id, name | 204 | Pass · 204 Admin, 403 owner |
| Suspend or reactivate | PATCH /api/companies/{id}/status | A | id, status Active or Suspended | 204 | Pass · 204 both states, suspended login and old token 401 |
| Assign owner | PATCH /api/companies/{id}/owner | A | id, ownerUserId | 204 | Pass · 204 transfer, former owner loses privileged access |
| Read rules | GET /api/companies/{id}/attendance-rules | A, C | id | 200 Rules with companyId | Pass · 200 scoped, 401 missing token, 403 role, 404 foreign |
| Replace rules | PUT /api/companies/{id}/attendance-rules | A, O | id, Rules | 204 | Pass · 204 owner, 400 invalid days, 403 non-owner, 404 foreign |
| Read company audit history | GET /api/companies/{id}/audit-logs | A, O | id | 200 Audit[] | Pass · 200 owner, 403 former owner, 404 foreign |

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
| Sign in | POST /api/Auth/login | Public | email, password | 200 token, tokenType, expiresAt, user | Pass · 200 active and 401 suspended |
| List users | GET /api/Users | R | None | 200 User[] | Pass · 200 HR sees own employees, 403 Manager/Employee, 401 missing token |
| User detail | GET /api/Users/{id} | R | id | 200 User | Pass · 200 HR, 404 foreign and out-of-role |
| Create account | POST /api/Users | W | fullName, email, password, companyId, roleId | 201 User | Pass · 201 HR scoped to own company, 403 manager creation |
| Edit profile | PUT /api/Users/{id} | W | id, fullName, email | 204 | Pass · 204 HR |
| Change role | PATCH /api/Users/{id}/role | Admin or CompanyAdmin within W | id, roleId | 204 | Pass · 204 CompanyAdmin, 403 HR |
| Activate or disable | PATCH /api/Users/{id}/status | W | id, status Active or Inactive | 204 | Pass · 204 HR, stale token 401, owner deactivation 400 |

User = userId, fullName, email, companyId, roleId, roleName, status. Login user omits roleName and status. Non-admin creation uses the JWT company. Invalid roles can return 400, forbidden target roles 403, duplicate email 409. Users cannot change their own role or status. Transfer ownership before disabling an owner. No audit writes were identified in the reviewed UsersController. Confirm audit scope for role and status changes.

### [Employees](https://github.com/mohamed572003/shift_iq/blob/7bb4139/Controllers/EmployeesController.cs) · 5 routes

E = Admin across companies, CompanyAdmin and HR within their own company. The [service](https://github.com/mohamed572003/shift_iq/blob/7bb4139/Services/EmployeeService.cs) scopes both the linked user and department’s branch. Manager and Employee cannot access this controller.

| Function | Method and path | Access | Input | Success | Test evidence |
|---|---|---|---|---|---|
| List employees | GET /api/Employees | E | None | 200 Employee[] | Pass · 200 empty for other company, 403 Manager/Employee |
| Employee detail | GET /api/Employees/{id} | E | id | 200 Employee | Pass · 200 same company, 404 foreign |
| Create employee | POST /api/Employees | E | Fields plus userId | 201 Employee | Pass · 201 HR |
| Update employee | PUT /api/Employees/{id} | E | id, Fields | 204 | Pass · 204 HR with read-back, 404 foreign |
| Deactivate employee | DELETE /api/Employees/{id} | E | id | 204 | Pass · 204 HR with database check, 404 foreign |

Fields = departmentId, employeeNumber, jobTitle, status (Active or Inactive), hiredOn (ISO date). Employee = Fields plus userId and employeeId. The linked user must be HR, Manager or Employee. A department from another company is invalid. Delete preserves the employee record and sets its status to Inactive.

## Company rules evidence

| Scenario | Observed result |
|---|---|
| GPS accuracy | 110 m reported against a 100 m maximum returned 400 LOW_ACCURACY. |
| Geofence | At about 150 m from a fixed branch, a company radius of 100 m returned 400 OUTSIDE_GEOFENCE. Changing it to 200 m allowed check-in. The branch radius stayed at 500 m. |
| Grace period | Two employees checked into the same shift about 20 minutes after start. With company grace at 15 minutes the database stored Late. With 30 minutes it stored On Time. Shift grace stayed at 60 minutes. |
| Tenant boundary | A foreign read and write returned 404. The second company’s complete rules response was unchanged after the first company’s updates. |
| Ownership and suspension | Owner transfer removed the previous owner’s privileged access. Suspension invalidated an existing token while suspended and blocked login. Login succeeded after reactivation. |
| Audit trail | The run found all five company event types and verified the actor and old/new grace values on the latest rules change. |
| Working days | Duplicate and out-of-range days returned 400. Absence and streak calculations for a rest day still need a separate workflow test with the attendance team. |

[Check-in implementation](https://github.com/mohamed572003/shift_iq/blob/0e9cf08/Controllers/AttendanceController.cs#L186-L484) uses the branch company’s active rules. The endpoint is limited to Development and uses demo QR/device validation. These tests use synthetic coordinates and the demo fixture.

Re-run **Company rules integration** from GitHub Actions on main. The workflow starts a fresh SQL LocalDB instance, migrates the schema and creates synthetic records. No personal database backup or account credentials are required.

Build follow-up: NuGet reported NU1903 for Microsoft.Bcl.Cryptography 10.0.2 in the first run. Review the shared dependency separately with the maintainers. [Advisory](https://github.com/advisories/GHSA-jhxf-6qff-p2jg)
