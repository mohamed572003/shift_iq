USE ShiftIQDB;

INSERT INTO dbo.[Role] ([name])
SELECT v.RoleName
FROM (VALUES
    ('Admin'),
    ('CompanyAdmin'),
    ('HR'),
    ('Manager'),
    ('Employee')
) AS v(RoleName)
WHERE NOT EXISTS (
    SELECT 1
    FROM dbo.[Role] r
    WHERE r.[name] = v.RoleName
);
