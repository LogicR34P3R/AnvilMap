using System.Collections.Generic;

namespace AnvilMap.Generator;

internal sealed record ProjectionInitializer(string FieldName, string FieldType, string Expression, IReadOnlyCollection<string> BindTypes);
