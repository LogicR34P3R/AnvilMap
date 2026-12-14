SELECT [o].[Id], [o].[Name], CASE
    WHEN [a].[Discriminator] IN (N'Dog', N'Puppy') THEN CAST(1 AS bit)
    ELSE CAST(0 AS bit)
END, CASE
    WHEN [a].[Discriminator] = N'Puppy' THEN CAST(1 AS bit)
    ELSE CAST(0 AS bit)
END, [a].[AgeWeeks], [a].[Breed], [a].[Id], [a].[Name], CASE
    WHEN [a].[Discriminator] = N'Cat' THEN CAST(1 AS bit)
    ELSE CAST(0 AS bit)
END, [a].[IsIndoor], CASE
    WHEN [a0].[Discriminator] IN (N'Dog', N'Puppy') THEN CAST(1 AS bit)
    ELSE CAST(0 AS bit)
END, CASE
    WHEN [a0].[Discriminator] = N'Puppy' THEN CAST(1 AS bit)
    ELSE CAST(0 AS bit)
END, [a0].[AgeWeeks], [a0].[Breed], [a0].[Id], [a0].[Name], CASE
    WHEN [a0].[Discriminator] = N'Cat' THEN CAST(1 AS bit)
    ELSE CAST(0 AS bit)
END, [a0].[IsIndoor]
FROM [Owners] AS [o]
INNER JOIN [Animals] AS [a] ON [o].[FavoriteId] = [a].[Id]
LEFT JOIN [Animals] AS [a0] ON [o].[Id] = [a0].[OwnerId]
ORDER BY [o].[Id], [a].[Id]
