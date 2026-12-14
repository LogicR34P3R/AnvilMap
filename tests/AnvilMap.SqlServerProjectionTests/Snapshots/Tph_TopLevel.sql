SELECT CASE
    WHEN [a].[Discriminator] IN (N'Dog', N'Puppy') THEN CAST(1 AS bit)
    ELSE CAST(0 AS bit)
END, CASE
    WHEN [a].[Discriminator] = N'Puppy' THEN CAST(1 AS bit)
    ELSE CAST(0 AS bit)
END, [a].[AgeWeeks], [a].[Breed], [a].[Id], [a].[Name], CASE
    WHEN [a].[Discriminator] = N'Cat' THEN CAST(1 AS bit)
    ELSE CAST(0 AS bit)
END, [a].[IsIndoor]
FROM [Animals] AS [a]
