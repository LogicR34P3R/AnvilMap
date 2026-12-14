SELECT CASE
    WHEN [a].[Discriminator] = N'Puppy' THEN CAST(1 AS bit)
    ELSE CAST(0 AS bit)
END, [a].[AgeWeeks], [a].[Breed], [a].[Id], [a].[Name]
FROM [Animals] AS [a]
WHERE [a].[Discriminator] IN (N'Dog', N'Puppy')
