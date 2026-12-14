SELECT [c].[Id], [c].[FirstName] + N' ' + [c].[LastName], CASE
    WHEN [c].[Tier] = 0 THEN 'Basic'
    WHEN [c].[Tier] = 1 THEN 'Gold'
    ELSE CONVERT(varchar(11), CAST([c].[Tier] AS int))
END, CAST([c].[Tier] AS int), [c].[JoinedOn], [c].[Balance], [c].[Score], [a].[City], [a0].[City], [a].[Street], CASE
    WHEN [a0].[Id] IS NULL THEN CAST(1 AS bit)
    ELSE CAST(0 AS bit)
END, [a0].[Street], [a].[Id], [a0].[Id], [o].[Number], [o].[Total], [o].[Id], [o0].[Number], [o0].[Total], [o0].[Id]
FROM [Customers] AS [c]
INNER JOIN [Address] AS [a] ON [c].[AddressId] = [a].[Id]
LEFT JOIN [Address] AS [a0] ON [c].[MailingAddressId] = [a0].[Id]
LEFT JOIN [Order] AS [o] ON [c].[Id] = [o].[CustomerId]
LEFT JOIN [Order] AS [o0] ON [c].[Id] = [o0].[CustomerId]
ORDER BY [c].[Id], [a].[Id], [a0].[Id], [o].[Id]
