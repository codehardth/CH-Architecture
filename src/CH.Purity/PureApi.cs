using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace CH.Architecture;

/// <summary>
/// Standard library members that depend only on their arguments. A name on this list is not enough:
/// Doubt() also checks the delegates, comparers, cultures and sequences passed to it. Do not add a member
/// without a case in Effects or Unknown for whatever its arguments can smuggle in.
/// </summary>
public static class PureApi
{
    static readonly HashSet<string> Collections = ["ImmutableArray", "ImmutableList", "ImmutableDictionary", "ImmutableHashSet",
        "ImmutableSortedSet", "ImmutableSortedDictionary", "ImmutableQueue", "ImmutableStack"];
    // SortedSet<T> can be a live GetViewBetween view. Refreshing its size or enumerating it
    // can invoke the supplied comparer, including via Enumerable.Count().
    static readonly HashSet<string> Concrete = ["List", "Dictionary", "HashSet", "Queue", "Stack", "SortedDictionary"];
    static readonly HashSet<string> Decimals = ["Round", "Floor", "Ceiling", "Truncate", "Abs", "Min", "Max", "Clamp", "Add", "Subtract", "Multiply",
        "Divide", "Remainder", "Negate", "Sign", "Compare", "CompareTo", "Equals", ".ctor"];
    static readonly HashSet<string> Dates = [".ctor", "Date", "Day", "DayOfWeek", "DayOfYear", "Month", "Year", "Hour", "Minute", "Second", "Millisecond",
        "Ticks", "TimeOfDay", "Kind", "Add", "AddDays", "AddHours", "AddMinutes", "AddMonths", "AddSeconds", "AddMilliseconds", "AddTicks", "AddYears",
        "Subtract", "Compare", "CompareTo", "Equals", "DaysInMonth", "IsLeapYear", "SpecifyKind", "MinValue", "MaxValue", "UnixEpoch"];
    static readonly HashSet<string> Text = ["Length", "this[]", "Empty", "IsNullOrEmpty", "IsNullOrWhiteSpace", "Trim", "TrimStart", "TrimEnd", "Substring",
        "PadLeft", "PadRight", "ToUpperInvariant", "ToLowerInvariant", "op_Equality", "op_Inequality", "Contains", "Equals", "Replace", "Split", "Join"];
    static readonly HashSet<string> Equality = ["Distinct", "Union", "Except", "Intersect", "Contains", "SequenceEqual", "ToHashSet", "ToImmutableHashSet",
        "IndexOf", "LastIndexOf", "Remove", "RemoveRange", "Replace"];
    static readonly HashSet<string> Order = ["Order", "OrderDescending", "Min", "Max", "Sort", "BinarySearch", "ToImmutableSortedSet"];
    static readonly HashSet<string> Structural = ["Count", "IsEmpty", "Keys", "Values", "Empty", "Clear", "GetEnumerator"];

    // Constructors that only store their arguments. AggregateException enumerates a sequence and
    // Win32Exception reads the last system error, so neither belongs here.
    static readonly HashSet<string> Exceptions = ["System.Exception", "System.ArgumentException", "System.ArgumentNullException",
        "System.ArgumentOutOfRangeException", "System.ArithmeticException", "System.DivideByZeroException", "System.FormatException",
        "System.IndexOutOfRangeException", "System.InvalidCastException", "System.InvalidOperationException", "System.NotImplementedException",
        "System.NotSupportedException", "System.OverflowException", "System.Collections.Generic.KeyNotFoundException",
        "System.Diagnostics.UnreachableException"];

    static string Name(ITypeSymbol t) => t.ContainingType != null ? t.ToDisplayString() : t.ContainingNamespace?.ToDisplayString() + "." + t.Name;
    static bool IsNumber(ITypeSymbol t) => t.SpecialType is >= SpecialType.System_SByte and <= SpecialType.System_Double;
    static bool IsLinq(ITypeSymbol t) => Name(t) is "System.Linq.Enumerable" or "System.Linq.ImmutableArrayExtensions";
    static bool IsCollection(ITypeSymbol t) => t.ContainingType is null && Collections.Contains(t.Name) &&
        t.ContainingNamespace?.ToDisplayString() == "System.Collections.Immutable";

    /// <summary>
    /// Reports a broken precondition instead of returning a value: creating an exception, a ThrowIf helper or
    /// Debug.Assert. Which inputs fail is fixed by the arguments, and those are checked like any other expression.
    /// </summary>
    public static bool IsFailure(ISymbol member)
    {
        if (member is not IMethodSymbol { ContainingType: { } owner } method) return false;
        var type = Name(owner);
        if (type == "System.Diagnostics.Debug") return method.Name == "Assert" &&
            // The params overload formats arbitrary objects.
            !method.Parameters.Any(p => p.Type is IArrayTypeSymbol || p.IsParams);
        if (type == "System.Diagnostics.Debug.AssertInterpolatedStringHandler")
            return method.Name is ".ctor" or "AppendLiteral" or "AppendFormatted";
        return Exceptions.Contains(type) && (method.MethodKind == MethodKind.Constructor
            ? !method.Parameters.Any(p => p.Type.Name is "SerializationInfo" or "StreamingContext")
            : method.IsStatic && method.Name.StartsWith("ThrowIf", StringComparison.Ordinal));
    }

    /// <summary>Base constructors that need no finding, whether or not the source names them.</summary>
    public static bool IsSafeBase(IMethodSymbol ctor, Compilation compilation) => IsFailure(ctor) || IsEmptyBase(ctor, compilation) ||
        ListOwnership.IsList(ctor, compilation) && ListOwnership.Fresh(ctor);

    // Framework base classes whose constructor stores nothing and reads nothing.
    public static bool IsEmptyBase(IMethodSymbol ctor, Compilation compilation) =>
        ctor is { MethodKind: MethodKind.Constructor, Parameters.IsEmpty: true } &&
        Name(ctor.ContainingType) is "System.Object" or "System.Attribute" or "System.EventArgs" &&
        SymbolEqualityComparer.Default.Equals(ctor.ContainingAssembly, compilation.GetSpecialType(SpecialType.System_Object).ContainingAssembly);

    /// <summary>True when the member itself is safe. Use together with <see cref="Doubt"/>.</summary>
    public static bool Known(ISymbol member)
    {
        if (member.ContainingType is not { } owner) return false;
        var name = member.Name;
        var parameters = (member as IMethodSymbol)?.Parameters ?? [];
        if (IsFailure(member)) return true;
        if (IsLinq(owner)) return name is "Select" or "SelectMany" or "Where" or "Sum" or "Count"
            or "LongCount" or "Any" or "All" or "GroupBy" or "Distinct" or "Contains" or "SequenceEqual"
            or "Order" or "OrderDescending" or "OrderBy" or "OrderByDescending" or "ThenBy" or "ThenByDescending"
            or "Min" or "Max" or "Average" or "MinBy" or "MaxBy" or "First" or "FirstOrDefault"
            or "Last" or "LastOrDefault" or "Single" or "SingleOrDefault" or "Take" or "Skip" or "Reverse"
            or "ToArray" or "ToList" or "ToDictionary" or "ToHashSet" or "ToLookup" or "Range" or "Empty"
            or "Concat" or "Append" or "Prepend" or "Cast" or "OfType" or "ToImmutableArray";
        // A Calendar is executable behavior, including in DateTime and DateOnly constructors.
        if (parameters.Any(p => Name(p.Type) == "System.Globalization.Calendar")) return false;
        if (IsCollection(owner)) return name is not ("CopyTo" or "CreateBuilder" or "ToBuilder");
        // Text conversion is safe only with an explicit provider. Doubt() requires the invariant one.
        bool pinned = parameters.Any(p => p.Type.Name == "IFormatProvider");
        bool converts = name is "ToString" or "Parse" or "TryParse" or "ParseExact" or "TryParseExact";
        if (IsNumber(owner) && converts) return pinned;
        bool op = name.StartsWith("op_", StringComparison.Ordinal);
        return Name(owner) switch
        {
            "System.Array" => name is "Length" or "LongLength" or "Rank" or "GetLength",
            // Only the concrete types above. An interface such as IReadOnlyList can hide any code.
            _ when Concrete.Contains(owner.Name) && owner.ContainingNamespace?.ToDisplayString() == "System.Collections.Generic" => name == "Count",
            "System.Decimal" => op || Decimals.Contains(name),
            // DateTime.Parse can convert to local time, so only ToString is accepted.
            "System.DateTime" => op || Dates.Contains(name) || name == "ToString" && pinned,
            "System.DateOnly" or "System.TimeOnly" or "System.TimeSpan" => converts ? pinned : name != "TryFormat" &&
                !name.StartsWith("ToLong", StringComparison.Ordinal) && !name.StartsWith("ToShort", StringComparison.Ordinal),
            "System.Nullable" => name is "HasValue" or "Value" or "GetValueOrDefault" or ".ctor",
            "System.Guid" => name is "Empty" or "op_Equality" or "op_Inequality",
            "System.Char" => name.StartsWith("Is", StringComparison.Ordinal) || name.EndsWith("Invariant", StringComparison.Ordinal),
            "System.Globalization.CultureInfo" => name == "InvariantCulture",
            "System.StringComparer" => name is "Ordinal" or "OrdinalIgnoreCase" or "InvariantCulture" or "InvariantCultureIgnoreCase",
            "System.String" => name == "Create" ? pinned && parameters.Length == 2 :
                name is "StartsWith" or "EndsWith" or "IndexOf" or "LastIndexOf" or "Compare"
                    // Without a StringComparison the string overloads of these use the current culture.
                    ? parameters.Any(p => p.Type.Name == "StringComparison") || parameters is [{ Type.SpecialType: SpecialType.System_Char }, ..]
                    : Text.Contains(name) && !parameters.Any(p => HoldsObjects(p.Type)) && member is not IMethodSymbol { IsGenericMethod: true },
            _ => false
        };
        static bool HoldsObjects(ITypeSymbol t) => t.SpecialType == SpecialType.System_Object || t is IArrayTypeSymbol { ElementType.SpecialType: SpecialType.System_Object }
            || t is INamedTypeSymbol { TypeArguments: [{ SpecialType: SpecialType.System_Object }] };
    }

    /// <summary>Why a use of a known member still needs a person, or null.</summary>
    public static string? Doubt(IOperation op, ISymbol member)
    {
        bool pinnedComparer = false;
        // ThrowIfGreaterThan and its siblings call CompareTo, Equals or a static interface member of T.
        if (IsFailure(member) && member is IMethodSymbol { TypeArguments: { Length: > 0 } compared } && !member.Name.StartsWith("Append", StringComparison.Ordinal))
            return compared.FirstOrDefault(t => !PlainOrder(t)) is { } custom ? "Custom comparison on " + custom.Name : null;
        if (op is IMethodReferenceOperation r && r.Method.Parameters.Any(p => p.Type.TypeKind is TypeKind.Delegate or TypeKind.Interface || p.Type.Name is "StringComparison" or "CultureInfo"))
            return "Arguments not visible in a method group";
        if (op is IInvocationOperation call)
            foreach (var a in call.Arguments)
            {
                if (a.Parameter?.Type is not { } type) continue;
                var value = Formatting.Strip(a.Value);
                if (type.TypeKind == TypeKind.Delegate && !IsNull(value) &&
                    value is not IDelegateCreationOperation { Target: IAnonymousFunctionOperation or IMethodReferenceOperation }) return "Injected delegate";
                if (type.Name is "IFormatProvider" or "CultureInfo" && !IsStatic(value, "System.Globalization.CultureInfo", "InvariantCulture")) return "Culture not pinned";
                if (type.Name == "StringComparison" && value.ConstantValue.Value is not (2 or 3 or 4 or 5)) return "Culture not pinned";
                if (type.Name is "IComparer" or "IEqualityComparer" && !IsNull(value))
                {
                    if (!IsStatic(value, "System.StringComparer", null)) return "Injected comparer";
                    pinnedComparer = true;
                }
                if (member.Name == "SelectMany" && a.Parameter.Ordinal == 1 && !SafeSelector(value))
                    return "Deferred inner sequence";
                if (IsSequence(type) && !Materialized(value)) return "Deferred sequence";
                if (member is { Name: "ToString", ContainingType.SpecialType: SpecialType.System_DateTime } && type.SpecialType == SpecialType.System_String &&
                    (value.ConstantValue.Value is not string f || f is "U" or "o" or "O" || f.AsSpan().ContainsAny('z', 'K'))) return "Format can depend on the time zone";
            }
        return pinnedComparer ? null : Comparison(op, member);
    }

    // SelectMany enumerates what the selector returns, even for a materialized outer array.
    static bool SafeSelector(IOperation value)
    {
        if (value is not IDelegateCreationOperation { Target: IAnonymousFunctionOperation lambda }) return false;
        var exits = lambda.Body.Descendants().OfType<IReturnOperation>().ToArray();
        return exits.Length > 0 && exits.All(r => r.ReturnedValue != null && Materialized(r.ReturnedValue));
    }

    static bool IsNull(IOperation v) => v.ConstantValue is { HasValue: true, Value: null } || v is IDefaultValueOperation;
    static bool IsStatic(IOperation v, string type, string? name) => v is IPropertyReferenceOperation { Instance: null } p &&
        Name(p.Property.ContainingType) == type && (name is null ? Known(p.Property) : p.Property.Name == name);
    static bool IsSequence(ITypeSymbol t) => t.TypeKind == TypeKind.Interface &&
        t.AllInterfaces.Append(t).Any(i => i.SpecialType == SpecialType.System_Collections_IEnumerable);

    // Library calls that compare values run Equals, GetHashCode or CompareTo of the element type.
    static string? Comparison(IOperation op, ISymbol member)
    {
        var owner = member.ContainingType;
        var method = member as IMethodSymbol;
        bool sorted = owner.Name.StartsWith("ImmutableSorted", StringComparison.Ordinal);
        bool hashed = owner.Name is "ImmutableDictionary" or "ImmutableHashSet";
        if (!IsLinq(owner) && !IsCollection(owner) || (sorted || hashed) && Structural.Contains(member.Name)) return null;
        var ordered = sorted || Order.Contains(member.Name) || member.Name.StartsWith("ToImmutableSorted", StringComparison.Ordinal) ||
            member.Name.StartsWith("OrderBy", StringComparison.Ordinal) || member.Name.StartsWith("ThenBy", StringComparison.Ordinal) || member.Name is "MinBy" or "MaxBy";
        var arguments = Arguments(method?.OriginalDefinition.TypeParameters, method?.TypeArguments)
            .Concat(Arguments(owner.OriginalDefinition.TypeParameters, owner.TypeArguments)).ToArray();
        var keys = arguments.Where(a => a.Name == "TKey").Select(a => a.Type).ToArray();
        if (keys.Length == 0 && (sorted || hashed || Equality.Contains(member.Name) || Order.Contains(member.Name)))
            // Max(x => x.Amount) compares amounts, not the elements.
            keys = member.Name is "Min" or "Max" && method != null ? [method.ReturnType] : [.. arguments.Select(a => a.Type)];
        if (keys.FirstOrDefault(k => ordered ? !PlainOrder(k) : !PlainEquality(k)) is { } key)
            return ordered && Unwrap(key).SpecialType == SpecialType.System_String ? "Culture-dependent ordering" : "Custom comparison on " + key.Name;
        if ((sorted || hashed) && (member.Name is "Contains" or "ContainsValue" || member.Name.StartsWith("Add", StringComparison.Ordinal) ||
                member.Name.StartsWith("SetItem", StringComparison.Ordinal)) &&
            arguments.FirstOrDefault(a => a.Name == "TValue" && !PlainEquality(a.Type)) is { Type: { } value }) return "Custom comparison on " + value.Name;
        return null;

        static IEnumerable<(string Name, ITypeSymbol Type)> Arguments(IEnumerable<ITypeParameterSymbol>? p, IEnumerable<ITypeSymbol>? a) =>
            p is null || a is null ? [] : p.Zip(a, (x, y) => (x.Name, y));
    }

    static ITypeSymbol Unwrap(ITypeSymbol t) =>
        t is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } n ? n.TypeArguments[0] : t;

    static bool IsPlainValue(ITypeSymbol t) => t.TypeKind == TypeKind.Enum || t.SpecialType is >= SpecialType.System_Boolean and <= SpecialType.System_Double
        or SpecialType.System_DateTime || Name(t) is "System.Guid" or "System.DateOnly" or "System.TimeOnly" or "System.TimeSpan" or "System.DateTimeOffset";

    static bool PlainOrder(ITypeSymbol type) => Unwrap(type) is var t &&
        (IsPlainValue(t) || t is INamedTypeSymbol { IsTupleType: true } n && n.TupleElements.All(e => PlainOrder(e.Type)));

    /// <summary>Equality that only compares plain values. Needs source, because metadata hides private fields.</summary>
    public static bool PlainEquality(ITypeSymbol type, int depth = 0)
    {
        var t = Unwrap(type);
        if (depth > 8) return false;
        if (IsPlainValue(t) || t.SpecialType == SpecialType.System_String || Name(t) == "System.Collections.Immutable.ImmutableArray") return true;
        if (t is not INamedTypeSymbol n) return false;
        if (n.IsTupleType) return n.TupleElements.All(e => PlainEquality(e.Type, depth + 1));
        if (n.IsAnonymousType) return n.GetMembers().OfType<IPropertySymbol>().All(p => PlainEquality(p.Type, depth + 1));
        if (!n.IsRecord || n.DeclaringSyntaxReferences.IsEmpty || !n.IsSealed && !n.IsValueType) return false;
        for (var level = n; level is { IsRecord: true }; level = level.BaseType)
            if (level.DeclaringSyntaxReferences.IsEmpty ||
                level.GetMembers().Any(m => m.Name is "Equals" or "GetHashCode" or "EqualityContract" && !m.IsImplicitlyDeclared) ||
                level.GetMembers().OfType<IFieldSymbol>().Any(f => !f.IsStatic && !PlainEquality(f.Type, depth + 1))) return false;
        return true;
    }

    /// <summary>Enumerating this runs no code beyond what is already checked.</summary>
    public static bool Materialized(IOperation operation) => Materialized(operation, 0);
    static bool Materialized(IOperation operation, int depth)
    {
        var value = Formatting.Strip(operation);
        if (depth > 8 || value.Type is not { } type) return false;
        if (type is IArrayTypeSymbol || type.SpecialType == SpecialType.System_String || IsCollection(type) ||
            type.TypeKind == TypeKind.Class && Concrete.Contains(type.Name) && type.ContainingNamespace.ToDisplayString() == "System.Collections.Generic") return true;
        return value switch
        {
            // The arguments of this call are checked where it is written.
            IInvocationOperation i => IsLinq(i.TargetMethod.ContainingType),
            ITranslatedQueryOperation q => Materialized(q.Operation, depth + 1),
            IParenthesizedOperation p => Materialized(p.Operand, depth + 1),
            ILocalReferenceOperation l => OnlyValue(l) is { } v && Materialized(v, depth + 1),
            _ => IsGrouping(value)
        };
    }

    // Only trust groups produced by GroupBy itself, never caller-supplied IGrouping objects.
    public static bool IsGrouping(IOperation? op)
    {
        if (op is not IParameterReferenceOperation { Type: { } t, Parameter: { Ordinal: 0 } parameter }
            || Name(t) != "System.Linq.IGrouping") return false;
        for (var p = op.Parent; p != null; p = p.Parent)
        {
            if (p is not IAnonymousFunctionOperation f) continue;
            if (!SymbolEqualityComparer.Default.Equals(parameter.ContainingSymbol, f.Symbol) || !IsInline(f)
                || f.Parent?.Parent?.Parent is not IInvocationOperation host) return false;
            var source = host.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == 0);
            return source != null && Formatting.Strip(source.Value) is IInvocationOperation group
                && IsLinq(group.TargetMethod.ContainingType) && group.TargetMethod.Name == "GroupBy"
                && !group.TargetMethod.Parameters.Any(a => a.Name == "resultSelector");
        }
        return false;
    }

    /// <summary>A lambda written directly as an argument of a known member runs as part of the enclosing body.</summary>
    public static bool IsInline(IAnonymousFunctionOperation f) =>
        f.Parent is IDelegateCreationOperation { Parent: IArgumentOperation { Parent: IInvocationOperation host } } && Known(host.TargetMethod);

    // The initializer of a local that is never written again.
    static IOperation? OnlyValue(ILocalReferenceOperation use)
    {
        IOperation root = use;
        while (root.Parent != null) root = root.Parent;
        bool IsUse(IOperation o) => o is ILocalReferenceOperation l && SymbolEqualityComparer.Default.Equals(l.Local, use.Local);
        IOperation? initial = null;
        foreach (var o in root.DescendantsAndSelf())
        {
            if (o is IVariableDeclaratorOperation d && SymbolEqualityComparer.Default.Equals(d.Symbol, use.Local)) initial = d.GetVariableInitializer()?.Value;
            if (o is IAssignmentOperation a && a.Target.DescendantsAndSelf().Any(IsUse) ||
                o is IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out } g && IsUse(g.Value) || o is IAddressOfOperation p && IsUse(p.Reference) ||
                o is IVariableDeclaratorOperation { Symbol.RefKind: not RefKind.None } alias && alias.DescendantsAndSelf().Any(IsUse)) return null;
        }
        return initial;
    }

    /// <summary>Interpolation inside string.Create with the invariant culture.</summary>
    public static bool IsPinned(IOperation op)
    {
        // A concatenation or an inner interpolation creates its own text before the handler sees it.
        if (op is IBinaryOperation or ICompoundAssignmentOperation) return false;
        if (op is IInvocationOperation { IsImplicit: true, Parent: IInterpolatedStringAppendOperation append }) op = append;
        for (var p = op.Parent; p != null; p = p.Parent)
            if (p is IInterpolationOperation or IInterpolatedStringAppendOperation) return false;
            else if (p is IInvocationOperation { TargetMethod: { Name: "Create", ContainingType.SpecialType: SpecialType.System_String } m } call)
                return Known(m) && Doubt(call, m) == null;
            else if (p is IAnonymousFunctionOperation) return false;
        return false;
    }
}
