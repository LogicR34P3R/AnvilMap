SELECT CASE
    WHEN [c].[Id] IS NOT NULL THEN CAST(1 AS bit)
    ELSE CAST(0 AS bit)
END, [c].[Seats], [v].[Id], [v].[Plate], CASE
    WHEN [t].[Id] IS NOT NULL THEN CAST(1 AS bit)
    ELSE CAST(0 AS bit)
END, [t].[PayloadTons]
FROM [Vehicles] AS [v]
LEFT JOIN [Cars] AS [c] ON [v].[Id] = [c].[Id]
LEFT JOIN [Trucks] AS [t] ON [v].[Id] = [t].[Id]
