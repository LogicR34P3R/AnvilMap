SELECT CASE
    WHEN [a].[Published] = CAST(1 AS bit) AND [a].[Body] <> N'' THEN [a].[Body]
END AS [Body], CASE
    WHEN [a].[Published] = CAST(1 AS bit) AND [a].[Body] <> N'' THEN COALESCE([a].[Summary], N'(draft)')
    ELSE N'(draft)'
END AS [Summary]
FROM [Articles] AS [a]
ORDER BY [a].[Id]
