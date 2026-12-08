# Topic Management v0.5 | Functional Implementation

Source of truth: week 1 FR-06, FR-07 and week 2 UC-05 to UC-10, UC-41.

## Scope
- Admin and Lecturer: create approved topics and update their information (Lecturer: own topics; Admin: all).
- Student: create draft topics, propose a topic, modify own draft/rejected proposal, resubmit for review.
- Lecturer: approve/reject pending student proposals; rejection requires a reason. TopicStateHistories records transitions; AuditEntries records important actions.
- Admin and lecturer author: open/close registration for approved topics only.
- Admin: create registration period and open/close registration period.
- Student: register an approved/open topic within an active/open period, view own registrations, cancel pending request. Database unique filtered index prevents two active registrations in one period even for concurrent requests.
- Roles: Students cannot read other students' drafts or pending proposals. Lecturer can review pending proposals; Students cannot approve their own proposals. Admin cannot use Lecturer approval endpoint.

## Differences/limitations
- Topic proposal state is stored in Topic.Status; there is no duplicate Proposal table.
- Topic registrations stay PENDING (until future lecturer assignment workflow). No Project is created at this stage.
- Topic registration request is distinct from Lecturer Request; the latter remains skeleton.
- There is no accepted/rejected TopicRegistration action in v0.5; confirmed guide assignment is a future step.
- Hard deletion/cancellation of a topic proposal is deferred because the functional specification does not define cancellation history/retention rules. Cancelling a pending *topic registration* is supported.
- Tests use EF InMemory and cannot prove SQL Server query translation or migration. Before acceptance, run real SQL Server smoke tests.
- Current topic review policy: any Lecturer can review a PENDING_APPROVAL proposal. Assignment to a specific lecturer is not defined in the analysis and requires a future rule.
- Approved topics do not automatically become available: Admin (or lecturer author) explicitly opens registration.

## DB changes (only four tables)
`Topics`, `TopicStateHistories`, `TopicRegistrations`, `RegistrationPeriods`.
The existing Users/Roles/Students/Lecturers/AuditEntries remain unchanged.

### Current installation

Database installation is now consolidated in `database/StudentProjectsFull.sql`. For a new/empty database, execute that single file once and point `ConnectionStrings:Default` at it. No old per-version SQL, preview-generation helper or stage migration command is needed.

An existing database and its rows are retained. The consolidated SQL refuses to recreate an existing schema. See [database/README.md](../database/README.md).

## Real SQL Server smoke test
1. Admin creates period starting yesterday, ending tomorrow, open=true.
2. Admin creates an approved topic and opens registration.
3. Student registers once and receives 201; second registration same period receives 409; cancellation releases registration slot.
4. Student creates proposal, Lecturer rejects with reason, Student edits/resubmits, Lecturer approves.
5. Verify student cannot see another student's draft or modify their topic. Verify Admin cannot approve on Lecturer endpoint.
6. Refresh pages; ensure persistent rows and zero HTTP 500.

## EF baseline

The historical EF migration files remain in source for compatibility with the existing model/history. They are not the installation procedure. The complete SQL records those five baseline IDs after creating the corresponding complete schema; it does not require replaying the historical stages.
