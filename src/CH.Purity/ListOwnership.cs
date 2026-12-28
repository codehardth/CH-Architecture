using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace CH.Architecture;

/// <summary>Small, whole-body proof for concrete List&lt;T&gt;. Unknown uses invalidate every local alias.</summary>
internal static class ListOwnership
{
    internal enum Origin { Local, External, Unknown }

    internal static bool IsList(IMethodSymbol method, Compilation compilation) =>
        method.ContainingType is { Name:"List", Arity:1 } type &&
        type.ContainingAssembly.Identity.Name is "System.Collections" or "System.Private.CoreLib" or "mscorlib" &&
        !SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly) &&
        SymbolEqualityComparer.Default.Equals(type.OriginalDefinition,
            compilation.GetTypeByMetadataName("System.Collections.Generic.List`1"));

    internal static bool Fresh(IMethodSymbol m) => m.MethodKind == MethodKind.Constructor &&
        m.Parameters is [] or [{ Type.SpecialType:SpecialType.System_Int32 }];

    internal static bool Mutates(IMethodSymbol m) => m.Name is "Add" or "AddRange" or "Insert" or "InsertRange"
        or "Clear" or "Remove" or "RemoveAt" or "RemoveRange" or "RemoveAll" or "Reverse" or "Sort"
        or "TrimExcess" or "EnsureCapacity";

    // Sorting and equality can execute user code. Enumerating even an array-like interface can do so too.
    internal static bool Simple(IInvocationOperation call) => call.TargetMethod.Name switch
    {
        "Add" or "Clear" or "Insert" or "RemoveAt" or "RemoveRange" or "Reverse" or "ToArray" => true,
        "Remove" or "Contains" => PureApi.PlainEquality(call.TargetMethod.ContainingType.TypeArguments[0]),
        "AddRange" or "InsertRange" => call.Arguments.Any(a => a.Parameter?.Name == "collection" &&
            Formatting.Strip(a.Value).Type is IArrayTypeSymbol),
        _ => false
    };

    static bool Same(ISymbol a, ISymbol b) => SymbolEqualityComparer.Default.Equals(a, b);
    static bool Storage(IOperation op) => op is IFieldReferenceOperation
        { Instance: null or IInstanceReferenceOperation { ReferenceKind:InstanceReferenceKind.ContainingTypeInstance }
            or IParameterReferenceOperation };

    // A ?. call uses a placeholder for the receiver. Only unwrap that binding
    // and identity casts. Conversions that can change the value stay opaque.
    static IOperation Receiver(IOperation value)
    {
        if (value is IConditionalAccessInstanceOperation)
        {
            var parent = value.Parent;
            while (parent != null && parent is not IConditionalAccessOperation) parent = parent.Parent;
            if (parent is IConditionalAccessOperation access) value = access.Operation;
        }
        while (value is IConversionOperation { Conversion.IsIdentity:true } cast) value = cast.Operand;
        return value;
    }

    internal static Origin Of(IInvocationOperation call, Compilation compilation)
    {
        if (call.Instance == null) return Origin.Unknown;
        var instance = Receiver(call.Instance);
        if (instance is not (ILocalReferenceOperation or IParameterReferenceOperation) && !Storage(instance))
            return Origin.Unknown;
        if (instance is IFieldReferenceOperation { Instance:null or IInstanceReferenceOperation })
            return Origin.External;
        var receiver = instance;

        IOperation root = call;
        while (root.Parent != null) root = root.Parent;
        var nodes = root.DescendantsAndSelf().ToArray();
        // Walk immutable alias declarations backwards to the allocation or external source.
        var visited = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        while (receiver is ILocalReferenceOperation local)
        {
            if (local.Local.RefKind != RefKind.None || !visited.Add(local.Local) || visited.Count > 32 ||
                nodes.OfType<IVariableDeclaratorOperation>().FirstOrDefault(d => Same(d.Symbol, local.Local))
                    ?.GetVariableInitializer()?.Value is not { } value) return Origin.Unknown;
            receiver = Receiver(value);
        }
        if (receiver is IParameterReferenceOperation parameter) visited.Add(parameter.Parameter);
        if (receiver is IFieldReferenceOperation { Instance:IParameterReferenceOperation holder })
            visited.Add(holder.Parameter);
        if (receiver is IParameterReferenceOperation || Storage(receiver))
        {
            // A reassigned parameter or alias need no longer refer to the original list.
            foreach (var node in nodes)
                if (Reference(node) is { } s && visited.Contains(s) && MayRebind(node)) return Origin.Unknown;
            return Origin.External;
        }
        if (receiver is not IObjectCreationOperation { Constructor: { } ctor, Initializer:null,
                Parent: IVariableInitializerOperation { Parent: IVariableDeclaratorOperation declaration } }
            || !IsList(ctor, compilation) || !Fresh(ctor)) return Origin.Unknown;

        // Examine all uses, even those after the write. No alias can be returned, captured,
        // passed by reference, stored, converted to a live view, or handed to other code.
        var aliases = new HashSet<ISymbol>(SymbolEqualityComparer.Default) { declaration.Symbol };
        foreach (var node in nodes)
        {
            if (node is not ILocalReferenceOperation use || !aliases.Contains(use.Local)) continue;
            if (Scope(use) != Scope(declaration)) return Origin.Unknown;
            IOperation reference = use;
            while (reference.Parent is IConversionOperation { Conversion.IsIdentity:true } cast) reference = cast;
            var parent = reference.Parent is IConditionalAccessOperation access && access.Operation == reference
                ? access.WhenNotNull : reference.Parent;
            switch (parent)
            {
                case IVariableInitializerOperation { Parent: IVariableDeclaratorOperation alias }
                    when alias.Symbol.RefKind == RefKind.None && Same(alias.Symbol.Type, declaration.Symbol.Type):
                    aliases.Add(alias.Symbol);
                    break;
                case IPropertyReferenceOperation { Property.Name:"Count" } p when p.Instance != null && Receiver(p.Instance) == use:
                    break;
                case IInvocationOperation c when c.Instance != null && Receiver(c.Instance) == use && IsList(c.TargetMethod, compilation) && Simple(c):
                    break;
                default: return Origin.Unknown;
            }
        }
        return instance is ILocalReferenceOperation item && aliases.Contains(item.Local) ? Origin.Local : Origin.Unknown;
    }

    static ISymbol? Reference(IOperation node) => node switch
    {
        ILocalReferenceOperation l => l.Local,
        IParameterReferenceOperation p => p.Parameter,
        _ => null
    };

    static bool MayRebind(IOperation node)
    {
        while (node.Parent is ITupleOperation or IParenthesizedOperation or IConditionalOperation { IsRef:true }) node = node.Parent;
        return node.Parent is IAssignmentOperation a && (a.Target == node || a is ISimpleAssignmentOperation { IsRef:true })
            || node.Parent is IArgumentOperation { Parameter.RefKind:RefKind.Ref or RefKind.Out }
                or IVariableInitializerOperation { Parent: IVariableDeclaratorOperation { Symbol.RefKind:not RefKind.None } };
    }

    static IOperation? Scope(IOperation? node)
    {
        while (node is not (null or IAnonymousFunctionOperation or ILocalFunctionOperation)) node = node.Parent;
        return node;
    }
}
