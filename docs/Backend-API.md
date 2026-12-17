# ShiftIQ backend API reference | Weeks 5–6

**17 December 2026 · Integration review**  
Routes are case-insensitive. Send JSON and a bearer JWT for protected operations. Path IDs are integers. A 204 response has no body. Tokens and passwords must stay out of logs and screenshots.

## Modules and evidence

| Module | Operations | Access and evidence |
|---|---:|---|
| [Login, company rules, users and employees](ShiftIQ-Week6-API.md) | 21 | Linked contract includes request and response fields, roles, validation and results for each route. |
| Organization, shifts and reports | 21 | HTTP tests against SQL Server LocalDB. See details below. |
| Attendance, today and points | 9 | Check-in exercised in the same run. Other operations reviewed in source. |
| Leave and corrections | 10 | Source review only |
| Rewards, redemption and notifications | 14 | Source review only |

[Automated test results](https://github.com/mohamed572003/shift_iq/actions/runs/49940476645) · [Test program](../tests/CompanyRules/Smoke.cs.txt) · [Backend implementation](../Controllers)

**75 business operations.** Each operation listed exists in the reviewed implementation. The separate diagnostic and sample routes are excluded from this count. The report and organization tests exercise the HTTP server with temporary data. Dashboard rendering and frontend requirements matching remain separate checks.

## Organization, shifts and reports

All 21 operations below require **CompanyAdmin or HR**. Both roles are scoped to their own JWT company. Employee and Manager do not receive management access. CompanyAdmin includes the designated owner. Global Admin is not included in this tenant-facing role list. These 21 operations are available in normal Development and in frontend integration mode. Invalid inputs may return 400, missing credentials 401, disallowed roles 403, missing or foreign records 404 and state conflicts 409.

### Branches and departments

| Method and route | Purpose and input | Verified result |
|---|---|---|
| GET /api/branches | List own branches, no input | 200 Branch[] |
| GET /api/branches/{id} | Read branch by ID | 200 Branch, 404 foreign |
| POST /api/branches | Create using Branch fields without branchId | 201 Branch |
| PUT /api/branches/{id} | Update location or activity using Branch fields | 204 |
| DELETE /api/branches/{id} | Deactivate and retain history | 204 |
| GET /api/departments | List, optional branchId query | 200 Department[] |
| GET /api/departments/{id} | Read department | 200 Department, 404 foreign |
| POST /api/departments | Create with branchId and name | 201 Department |
| PUT /api/departments/{id} | Rename with name. Moving is unsupported | 204 |
| DELETE /api/departments/{id} | Delete empty department | 204, 409 if employees remain |

Branch fields are branchId, companyId, name, latitude, longitude, geofenceRadiusMeters and isActive. Supply coordinates and a radius of 1–10000 meters. Company ID defaults to the authenticated company. Branch activation defaults to true. Department fields are departmentId, branchId and name. Names are limited to 100 characters. Company attendance rules determine the radius at check-in. Changing a branch radius alone does not change that company rule.

### Shifts and assignments

Supply **companyId as a query parameter** for every operation here except POST /api/Shifts, which takes companyId in the body. It must match the JWT. Times are local HH:mm:ss, assignment dates are inclusive. The existing schedule policy reserves one assignment per employee per calendar date. Open-ended assignments block later dates until ended. Two shifts on the same date remain conflicting even with separate hours.

| Method and route | Purpose and additional input | Verified result |
|---|---|---|
| GET /api/Shifts | List company shifts | 200 Shift[], 403 employee, 404 foreign company |
| GET /api/Shifts/{shiftId} | Read shift | 200 Shift |
| POST /api/Shifts | Create using companyId, name, startTime, endTime, gracePeriodMinutes | 201 Shift |
| PUT /api/Shifts/{shiftId} | Change name, startTime, endTime, gracePeriodMinutes, optional isActive | 200 Shift |
| DELETE /api/Shifts/{shiftId} | Deactivate | 200 message |
| GET /api/ShiftAssignments | List assignments | 200 Assignment[] |
| GET /api/ShiftAssignments/employee/{employeeId} | List for employee | 200 Assignment[] |
| POST /api/ShiftAssignments | Assign with employeeId, shiftId, effectiveFrom and optional effectiveTo | 201 Assignment, 409 overlap |
| PUT /api/ShiftAssignments/{assignmentId}/end | End with effectiveTo | 200 message |

Shift includes shiftId, companyId, name, startTime, endTime, gracePeriodMinutes and isActive. Assignment includes assignmentId, employeeId, shiftId, effectiveFrom and effectiveTo. Check-in uses company grace. The report preserves the stored attendance status.

### Attendance reporting

| Method and route | Purpose | Verified result |
|---|---|---|
| GET /api/reports/attendance | Filter and aggregate | 200 JSON, 400 reversed dates, 403 employee |
| GET /api/reports/attendance/export | Export matching detail rows | 200 UTF-8 CSV with BOM and quoted text |

Both endpoints take **from** and **to** as inclusive Egypt-local dates (yyyy-MM-dd, maximum 366 days). Optional positive employeeId, departmentId and branchId filters combine with AND. Out-of-scope data does not appear.

~~~http
GET /api/reports/attendance?from=2026-12-01&to=2026-12-15&branchId=1
GET /api/reports/attendance/export?from=2026-12-01&to=2026-12-15&branchId=1
~~~

JSON contains from, to, summary, employees, departments, branches and rows. Each group includes its ID, name and summary. Rows contain employeeId, employee, departmentId, department, branchId, branch, assignmentId, date, status, checkInUtc, checkOutUtc, workedMinutes and overtimeMinutes.

- **present** counts recorded check-ins. **late** is a subset of present. Do not add them together.
- **absent** counts finished scheduled workdays without a punch or approved leave. **approvedLeave** counts excused scheduled dates. Open shifts, future dates and rest days do not create missing attendance.
- **workedMinutes** uses whole elapsed minutes. **overtimeMinutes** is positive excess over scheduled duration per shift. Missing checkout yields zero minutes until corrected.
- A night shift belongs to its local start date. The first punch per assignment and date is used. Current organization membership, schedule, activity flags and working days apply because historical versions are unavailable. Deactivated assignments or accounts can affect inferred historical absences.
- Test fixture: 22:00–06:00 shift, 22:30–07:30 actual, one approved leave and one missed date. Each filter returned present 1, late 1, absent 1, approvedLeave 1, workedMinutes 540 and overtimeMinutes 60. The CSV contained three detail rows and preserved a comma in the branch name.

## Attendance and points

JWT employee means a signed-in user with a linked employee. The attendance controller’s check-in, check-out, history, missing checkouts and assignment lookup are Development-only. Check-in uses demo device and QR validation. The frontend integration allowlist covers today, check-in, check-out, history and the three points reads.

| Method and route | Function and input | Response | Permission | Verification |
|---|---|---|---|---|
| GET /api/attendance/today | Current assignment, no input | 200 employeeId, shiftAssignmentId, hasActiveShift | JWT employee | Source |
| POST /api/Attendance/check-in | Record arrival with employeeId, shiftAssignmentId, deviceId, qrToken, latitude, longitude, accuracyMeters | 200 message, distanceMeters, attendance. Invalid GPS or distance 400 | JWT employee | Passed with two staff and company rules |
| POST /api/Attendance/check-out | Record exit with shiftAssignmentId | 200 message and attendance | JWT employee | Source |
| GET /api/Attendance/history | Read own records | 200 attendance list | JWT employee | Source |
| GET /api/Attendance/missing-checkouts | Find incomplete attendance | 200 missing records | JWT employee | Source |
| GET /api/Attendance/{shiftAssignmentId} | Latest attendance for assignment | 200 attendance or 404 | JWT employee | Source |
| GET /api/points/transactions | List transactions, optional page=1, pageSize=20 and type green/red/black | 200 items, total | JWT employee | Source |
| GET /api/points/summary | Read points | 200 balances by color, earnedThisMonth and streak data | JWT employee | Source |
| GET /api/points/streak | Read streak | 200 current and best streak data | JWT employee | Source |

## Leave and attendance corrections

**Source review only for all operations below.** No execution claim. “Undeclared” indicates no explicit authorization attribute found on the reviewed action or controller. Do not infer role checks from a supplied ID. Confirm access policy with the module owner before enabling these routes for integration. The current integration allowlist excludes both modules.

| Method and route | Function and input | Response | Access in source |
|---|---|---|---|
| POST /api/leave-requests | Submit employeeId, startDate, endDate, reason | 201 creation details | Undeclared |
| GET /api/leave-requests/my | Employee history by employeeId query | 200 requests | Undeclared |
| GET /api/leave-requests | Review list, no input | 200 requests | Undeclared |
| PUT /api/leave-requests/{id}/approve | Approve with reviewedBy, decisionNote | 200 decision | Undeclared |
| PUT /api/leave-requests/{id}/reject | Reject with reviewedBy, decisionNote | 200 decision | Undeclared |
| POST /api/attendance-corrections | Submit employeeId, attendanceId, reason and requestedCheckIn and/or requestedCheckOut | 201 correction status and message | JWT employee |
| GET /api/attendance-corrections/my | Own corrections, optional employeeId query | 200 requests | JWT employee |
| GET /api/attendance-corrections | Company review queue | 200 requests | HR, CompanyAdmin |
| PUT /api/attendance-corrections/{id}/approve | Approve with decisionNote | 200 status and attendanceStatus | HR, CompanyAdmin |
| PUT /api/attendance-corrections/{id}/reject | Reject with decisionNote | 200 decision | HR, CompanyAdmin |

## Rewards and notifications

**Source review only for all 14 operations.** Authorization is undeclared on the reviewed controllers. The integration allowlist excludes these routes. Access checks and tenant ownership require confirmation with the module owner.

| Method and route | Function and input | Response |
|---|---|---|
| GET /api/rewards | Catalog by companyId query | 200 rewards |
| GET /api/rewards/{id} | Reward detail | 200 reward |
| POST /api/rewards | Create with companyId, name, description, pointsRequired | 201 creation details |
| PUT /api/rewards/{id} | Edit name, description, pointsRequired and isActive | 200 update result |
| DELETE /api/rewards/{id} | Deactivate reward | 200 message |
| PUT /api/rewards/{id}/reactivate | Reactivate reward | 200 result |
| GET /api/employee-rewards/balance | Query employeeId | 200 employeeId, totalPoints, spentPoints, availablePoints |
| POST /api/employee-rewards/request | Redeem using employeeId and rewardId | 201 request details |
| GET /api/reward-requests | Review list by companyId query | 200 requests |
| POST /api/reward-requests/{id}/approve | Approve pending redemption | 200 decision |
| POST /api/reward-requests/{id}/reject | Reject pending redemption | 200 decision |
| GET /api/notifications | List by userId query | 200 notifications |
| GET /api/notifications/unread-count | Count unread by userId query | 200 userId, unreadCount |
| PUT /api/notifications/{id}/read | Mark read with userId query | 200 result or already-read message |

## Integration handoff

- Frontend origin in the reviewed development configuration is http://localhost:5173. Integration mode disables Swagger. In normal Development use Swagger with a valid token.
- Compare these contracts with the frontend team's page requirements. In particular, user administration, employee administration, leave, correction, notification and reward routes are outside the current integration allowlist. Their presence in source does not imply availability in that mode.
- Diagnostic routes outside the business count: GET /api/Test/secure (Admin, JWT check message), GET /weatherforecast (sample forecast list). Neither is intended for the dashboard.
- The workflow uses generated accounts and disposable SQL Server LocalDB. Re-run Company rules integration manually for a new application revision. The current path trigger watches the workflow and test directory.
