namespace Documents;

public static class Agreement
{
    private const string VersionField = "SchemaVersion";

    private static bool IsType(string expected, string actual) => expected == actual ||
        expected == "number" && actual is ("int" or "long" or "double" or "decimal");

    private static string? TypeOf(Shape shape, string name) => shape.Fields.FirstOrDefault(f => f.Name == name)?.Type;

    // Follows $jsonSchema: an absent field satisfies its property rule, and a name outside properties is allowed
    // unless the schema is closed.
    public static bool Accepts(Schema schema, Shape shape) =>
        schema.Required.All(name => TypeOf(shape, name) != null) &&
        schema.Properties.All(p => TypeOf(shape, p.Name) is not { } type || AcceptsValue(p, type, shape.Version)) &&
        (!schema.Closed || shape.Fields.All(f => schema.Properties.Any(p => p.Name == f.Name))) &&
        (schema.AnyOf.Length == 0 || schema.AnyOf.Any(s => Accepts(s, shape)));

    private static bool AcceptsValue(Property property, string type, int? version) =>
        (property.Schema.Types.Length == 0 || property.Schema.Types.Any(t => IsType(t, type))) &&
        (property.Schema.Values.Length == 0 ||
            property.Name == VersionField && property.Schema.Values.Any(v => v == version));

    public static bool CanRead(Reader reader, Shape shape) =>
        reader.Fields.All(f => TypeOf(shape, f.Name) is { } type ? f.Types.Any(t => IsType(t, type)) : !f.Enforced) &&
        (reader.Unknown != Unknown.Reject || shape.Fields.All(f => reader.Fields.Any(x => x.Name == f.Name)));

    private static string Label(Shape shape) => shape.Version is { } v ? "v" + v : "unversioned";

    private static Finding[] Reading(Reader reader, Shape shape)
    {
        var label = Label(shape);
        Finding?[] found = [
            .. reader.Fields.Select(f => TypeOf(shape, f.Name) is { } type
                ? !f.Types.Any(t => IsType(t, type)) ? new Finding("UnreadableType", $"{reader.Name} {f.Name} {type} in {label}")
                    // The driver puts null into a string member, even one marked as required.
                    : f.Needed && type == "null" ? new Finding("SilentDefault", $"{reader.Name} {f.Name} null in {label}") : null
                : f.Enforced ? new Finding("MissingField", $"{reader.Name} {f.Name} in {label}")
                : f.Needed && !f.HasDefault ? new Finding("SilentDefault", $"{reader.Name} {f.Name} in {label}") : null).ToArray(),
            .. shape.Fields.Where(f => !reader.Fields.Any(x => x.Name == f.Name))
                .Select(f => reader.Unknown == Unknown.Reject ? new Finding("UnknownField", $"{reader.Name} {f.Name} in {label}")
                    : reader.Unknown == Unknown.Ignore && reader.SavesWhole
                        ? new Finding("LostOnSave", $"{reader.Name} {f.Name} in {label}") : null).ToArray(),
            .. reader.ServerNumbers.Where(n => TypeOf(shape, n) is { } type && !IsType("number", type))
                .Select(n => new Finding("QueryTypeMismatch", $"{reader.Name} {n} {TypeOf(shape, n)} in {label}")).ToArray()
        ];
        return found.OfType<Finding>().ToArray();
    }

    // Documents that no writer produces today, but that the validator would let in.
    public static Shape Without(Shape shape, string name) =>
        shape with { Version = name == VersionField ? null : shape.Version, Fields = shape.Fields.Where(f => f.Name != name).ToArray() };

    public static Shape With(Shape shape, string name, string type) => shape with
    {
        Version = name == VersionField ? null : shape.Version,
        Fields = shape.Fields.Select(f => f.Name == name ? f with { Type = type } : f).ToArray()
    };

    public static Shape Extra(Shape shape) => shape with { Fields = [.. shape.Fields, new Field("Extra", "string")] };

    private static Finding[] Admitted(Schema schema, Reader reader, Shape written) => CanRead(reader, written)
        ? [
            .. reader.Fields.Where(f => f.Needed && TypeOf(written, f.Name) != null)
                .SelectMany(f => Gaps(schema, reader, written, f)).ToArray(),
            .. reader.ServerNumbers.Where(n => TypeOf(written, n) != null && Accepts(schema, With(written, n, "string")))
                .Select(n => new Finding("ValidatorAdmits", $"{n} string for a sum by {reader.Name}")).ToArray(),
            .. reader.Unknown == Unknown.Reject && Accepts(schema, Extra(written))
                ? new[] { new Finding("ValidatorAdmits", "unknown field for " + reader.Name) } : new Finding[0]
        ]
        : [];

    private static Finding[] Gaps(Schema schema, Reader reader, Shape written, Expected field)
    {
        string[] types = ["null", "bool"];
        Finding?[] found = [
            !field.HasDefault && Accepts(schema, Without(written, field.Name))
                ? new("ValidatorAdmits", $"{field.Name} missing for {reader.Name}") : null,
            .. types.Where(t => (t == "null" || !field.Types.Any(x => IsType(x, t))) && Accepts(schema, With(written, field.Name, t)))
                .Select(t => new Finding("ValidatorAdmits", $"{field.Name} {t} for {reader.Name}")).ToArray()
        ];
        return found.OfType<Finding>().ToArray();
    }

    private static bool Invalid(Declaration d) =>
        d.Versions.Length == 0 || d.Writers.Length + d.Readers.Length == 0 ||
        d.Writers.Select(w => w.Name).Distinct().Count() != d.Writers.Length ||
        d.Readers.Select(r => r.Name).Distinct().Count() != d.Readers.Length ||
        d.Writers.Any(w => Duplicate(w.Shape) || !d.Versions.Any(v => v == w.Shape.Version)) ||
        d.Readers.Any(r => r.Fields.Select(f => f.Name).Distinct().Count() != r.Fields.Length ||
            r.Fields.Any(f => f.Types.Length == 0));

    private static bool Duplicate(Shape shape) => shape.Fields.Select(f => f.Name).Distinct().Count() != shape.Fields.Length;

    private static bool Invalid(Snapshot s) =>
        s.Stored.Any(x => x.Count < 1 || Duplicate(x.Shape)) || s.Stored.Sum(x => x.Count) > s.Documents ||
        s.Validator is { } v && (v.Level is not ("off" or "moderate" or "strict") || v.Action is not ("error" or "warn" or "errorAndLog"));

    private static Finding[] Validation(Declaration d, Snapshot s)
    {
        if (s.Validator is not { } validator) return [new("NoValidator", "")];
        if (validator.Level == "off" || validator.Action == "warn")
            return [new("ValidatorNotEnforced", validator.Level + " " + validator.Action)];
        if (validator.Schema is not { } schema || validator.Unsupported.Length > 0) return [];
        return [
            .. d.Writers.Where(w => !Accepts(schema, w.Shape)).Select(w => new Finding("WriterRejected", w.Name)).ToArray(),
            .. d.Writers.SelectMany(w => AdmittedFor(d, schema, w.Shape)).ToArray(),
            .. s.Stored.Where(x => Accepts(schema, x.Shape)).SelectMany(x => AdmittedFor(d, schema, x.Shape)).ToArray(),
            .. d.Readers.Where(r => r.SavesWhole).SelectMany(r => Saving(d, schema, s, r, validator.Level == "moderate")).ToArray(),
            .. validator.Level == "strict" ? OldShapes(schema, s, "StoredInvalid") : new Finding[0]
        ];
    }

    private static string Key(Shape shape) =>
        shape.Version + ";" + string.Join(";", shape.Fields.Select(f => f.Name + ":" + f.Type).OrderBy(f => f, StringComparer.Ordinal));

    private static Shape[] Seen(Declaration d, Snapshot s) =>
        [.. s.Stored.Select(x => x.Shape).ToArray(), .. d.Writers.Select(w => w.Shape).ToArray()];

    // Moderate validation does not check an update to a document that was already invalid.
    private static Finding[] Saving(Declaration d, Schema schema, Snapshot s, Reader reader, bool moderate) =>
        Seen(d, s).Where(shape => CanRead(reader, shape) && (!moderate || Accepts(schema, shape)) &&
                reader.Saves.Any(x => Key(x.From) == Key(shape) && !Accepts(schema, x.To)))
            .Select(shape => new Finding("SaveRejected", $"{reader.Name} from {Label(shape)}")).ToArray();

    private static Finding[] UnknownSaves(Declaration d, Snapshot s, Reader reader) =>
        Seen(d, s).Where(shape => CanRead(reader, shape) && !reader.Saves.Any(x => Key(x.From) == Key(shape)))
            .Select(shape => new Finding("UnknownSave", $"{reader.Name} from {Label(shape)}")).ToArray();

    private static Finding[] AdmittedFor(Declaration d, Schema schema, Shape written) =>
        d.Readers.SelectMany(r => Admitted(schema, r, written)).ToArray();

    private static Finding[] OldShapes(Schema schema, Snapshot s, string code) =>
        s.Stored.Where(x => !Accepts(schema, x.Shape)).Select(x => new Finding(code, Label(x.Shape))).ToArray();

    private static Finding[] Reviews(Declaration d, Snapshot s) => [
        .. s.Stored.Where(x => x.Shape.Version == null).Select(x => new Finding("MissingVersion", "")).ToArray(),
        .. s.Stored.Where(x => x.Shape.Version is { } v && !d.Versions.Any(y => y == v))
            .Select(x => new Finding("UndeclaredVersion", Label(x.Shape))).ToArray(),
        .. d.Readers.Where(r => r.SavesWhole).SelectMany(r => UnknownSaves(d, s, r)).ToArray(),
        .. s.Stored.Sum(x => x.Count) < s.Documents ? new[] { new Finding("PartialScan", "") } : new Finding[0],
        .. s.Validator is { } u ? u.Unsupported.Select(k => new Finding("UnsupportedValidator", k)).ToArray() : new Finding[0],
        // Moderate validation leaves these documents editable, so they stay until someone migrates them.
        .. s.Validator is { Level: "moderate", Unsupported.Length: 0, Schema: { } schema }
            ? OldShapes(schema, s, "LegacyInvalid") : new Finding[0]
    ];

    private static Finding[] Read(Declaration d, Shape shape) => d.Readers.SelectMany(r => Reading(r, shape)).ToArray();

    // Other readers must also cope with what a whole save leaves behind.
    private static Finding[] ReadSaved(Declaration d, Snapshot s) => d.Readers.Where(r => r.SavesWhole)
        .SelectMany(r => r.Saves).Where(x => Stores(s, x.To)).SelectMany(x => Read(d, x.To)).ToArray();

    private static bool Stores(Snapshot s, Shape shape) =>
        s.Validator is not { Level: not "off", Action: not "warn", Schema: { } schema } || Accepts(schema, shape);

    private static Finding[] Sort(Finding[] findings) => findings.Distinct()
        .OrderBy(f => f.Code, StringComparer.Ordinal).ThenBy(f => f.Subject, StringComparer.Ordinal).ToArray();

    public static Result Check(Declaration declared, Snapshot actual)
    {
        if (Invalid(declared)) return new(Verdict.CheckFailed, [], [new("InvalidDeclaration", "")]);
        if (Invalid(actual)) return new(Verdict.CheckFailed, [], [new("InvalidSnapshot", "")]);
        // A reader must cope with what is stored now and with what active writers will add next.
        var violations = Sort([
            .. Validation(declared, actual),
            .. actual.Stored.SelectMany(x => Read(declared, x.Shape)).ToArray(),
            .. declared.Writers.SelectMany(w => Read(declared, w.Shape)).ToArray(),
            .. ReadSaved(declared, actual)
        ]);
        var reviews = Sort(Reviews(declared, actual));
        return new(violations.Length > 0 ? Verdict.Block : reviews.Length > 0 ? Verdict.Review : Verdict.Pass,
            violations, reviews);
    }
}
