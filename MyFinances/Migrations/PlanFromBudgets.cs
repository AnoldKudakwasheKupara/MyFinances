namespace MyFinances.Migrations
{
    /// <summary>
    /// The one-time step of the MonthlyPlan migration that gives everyone
    /// with budgets running today a first plan made from them, from the
    /// cycle running now (the calendar month, payday the 1st), in their
    /// reporting currency. Kept here, word for word, so the tests can run
    /// the same SQL; it only touches people who have no plan yet, so a
    /// second run changes nothing. Do not change it: it is part of the
    /// migration's history.
    ///
    /// - A monthly budget becomes a fixed line of its amount; a quarterly
    ///   one a third of it and a yearly one a twelfth, with a note.
    /// - Budgets on the same category make one line, their amounts added.
    /// - A budget in another currency is converted at the latest rate the
    ///   person recorded (either way round). With no rate it adds nothing
    ///   and its line says so, rather than guessing.
    /// - Lines are variable spending, with no rollover or ceiling.
    /// - The budgets themselves stay as they are.
    /// </summary>
    public static class PlanFromBudgets
    {
        public const string Sql = """
            INSERT INTO "Plans" ("UserId", "Name", "EffectiveFrom", "PayDay", "Currency", "Notes", "CreatedAt", "UpdatedAt")
            SELECT u."Id",
                   'My plan',
                   date_trunc('month', (now() AT TIME ZONE 'Africa/Harare'))::date,
                   1,
                   COALESCE(s."ReportingCurrency", 'USD'),
                   'Made from your budgets.',
                   now() AT TIME ZONE 'utc',
                   now() AT TIME ZONE 'utc'
            FROM "AspNetUsers" u
            LEFT JOIN "UserSettings" s ON s."UserId" = u."Id"
            WHERE NOT EXISTS (SELECT 1 FROM "Plans" p WHERE p."UserId" = u."Id")
              AND EXISTS (
                  SELECT 1 FROM "Budgets" b
                  WHERE b."UserId" = u."Id"
                    AND b."StartDate" <= (now() AT TIME ZONE 'Africa/Harare')::date
                    AND (b."EndDate" IS NULL OR b."EndDate" >= (now() AT TIME ZONE 'Africa/Harare')::date));

            WITH fresh AS (
                SELECT p."Id", p."UserId", p."Currency"
                FROM "Plans" p
                WHERE p."Notes" = 'Made from your budgets.'
                  AND NOT EXISTS (SELECT 1 FROM "PlanLines" l WHERE l."PlanId" = p."Id")
            ),
            running AS (
                SELECT f."Id" AS "PlanId", f."UserId", f."Currency" AS "PlanCurrency",
                       b."CategoryId", b."Name", b."Period", b."Amount", b."Currency",
                       CASE b."Period" WHEN 'Quarterly' THEN 3 WHEN 'Yearly' THEN 12 ELSE 1 END AS "Months",
                       CASE WHEN b."Currency" = f."Currency" THEN 1::numeric ELSE q.rate END AS "Rate"
                FROM fresh f
                JOIN "Budgets" b ON b."UserId" = f."UserId"
                LEFT JOIN LATERAL (
                    SELECT x.rate
                    FROM (
                        SELECT r."Rate" AS rate, r."EffectiveDate" AS on_date, 0 AS pref
                        FROM "ExchangeRates" r
                        WHERE r."UserId" = f."UserId" AND r."FromCurrency" = b."Currency" AND r."ToCurrency" = f."Currency"
                          AND r."EffectiveDate" <= (now() AT TIME ZONE 'Africa/Harare')::date
                        UNION ALL
                        SELECT 1 / NULLIF(r."Rate", 0), r."EffectiveDate", 1
                        FROM "ExchangeRates" r
                        WHERE r."UserId" = f."UserId" AND r."FromCurrency" = f."Currency" AND r."ToCurrency" = b."Currency"
                          AND r."EffectiveDate" <= (now() AT TIME ZONE 'Africa/Harare')::date
                    ) x
                    WHERE x.rate IS NOT NULL
                    ORDER BY x.on_date DESC, x.pref
                    LIMIT 1
                ) q ON TRUE
                WHERE b."StartDate" <= (now() AT TIME ZONE 'Africa/Harare')::date
                  AND (b."EndDate" IS NULL OR b."EndDate" >= (now() AT TIME ZONE 'Africa/Harare')::date)
            ),
            noted AS (
                SELECT r.*,
                       CASE
                           WHEN r."Rate" IS NULL THEN
                               'The ' || lower(r."Period") || ' budget "' || r."Name" || '" is in ' || r."Currency" ||
                               ' and there is no rate to ' || r."PlanCurrency" || ', so it is not counted. Enter the amount.'
                           WHEN r."Months" = 3 THEN
                               'From the quarterly budget "' || r."Name" || '" of ' || to_char(r."Amount", 'FM999999999990.00') || ' ' || r."Currency" || ', divided by 3.'
                           WHEN r."Months" = 12 THEN
                               'From the yearly budget "' || r."Name" || '" of ' || to_char(r."Amount", 'FM999999999990.00') || ' ' || r."Currency" || ', divided by 12.'
                           WHEN r."Currency" <> r."PlanCurrency" THEN
                               'From the budget "' || r."Name" || '" of ' || to_char(r."Amount", 'FM999999999990.00') || ' ' || r."Currency" || ', converted at the latest rate.'
                       END AS "Note"
                FROM running r
            )
            INSERT INTO "PlanLines" ("UserId", "PlanId", "Name", "CategoryId", "Group", "MemberId", "Mode", "Value", "PlanIncomeId",
                                     "Behaviour", "Rollover", "Ceiling", "Notes", "SortOrder", "CreatedAt", "UpdatedAt")
            SELECT n."UserId",
                   n."PlanId",
                   NULL,
                   n."CategoryId",
                   NULL,
                   NULL,
                   'Fixed',
                   round(COALESCE(sum(n."Amount" * n."Rate" / n."Months"), 0), 2),
                   NULL,
                   'Variable',
                   FALSE,
                   NULL,
                   left(string_agg(n."Note", ' ' ORDER BY n."Name"), 500),
                   (row_number() OVER (PARTITION BY n."PlanId" ORDER BY min(c."Name"))) - 1,
                   now() AT TIME ZONE 'utc',
                   now() AT TIME ZONE 'utc'
            FROM noted n
            JOIN "Categories" c ON c."Id" = n."CategoryId"
            GROUP BY n."UserId", n."PlanId", n."CategoryId";
            """;
    }
}
