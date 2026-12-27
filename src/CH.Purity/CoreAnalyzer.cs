using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace CH.Architecture;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CoreAnalyzer : DiagnosticAnalyzer
{
    static readonly DiagnosticDescriptor Block = new("FC012", "Forbidden Core operation",
        "{0}: {1}. Pass values to Core and perform effects in Shell", "Architecture", DiagnosticSeverity.Error, true);
    static readonly DiagnosticDescriptor Review = new("FC012U", "Unverified Core operation",
        "{0}: {1}. Inspect the implementation or move the boundary to Shell", "Architecture", DiagnosticSeverity.Warning, true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Block, Review];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterOperationAction(Check, OperationKind.Invocation, OperationKind.ObjectCreation,
            OperationKind.PropertyReference, OperationKind.FieldReference, OperationKind.MethodReference,
            OperationKind.SimpleAssignment, OperationKind.CompoundAssignment, OperationKind.CoalesceAssignment,
            OperationKind.DeconstructionAssignment, OperationKind.Increment, OperationKind.Decrement,
            OperationKind.DynamicInvocation, OperationKind.DynamicMemberReference, OperationKind.DynamicIndexerAccess,
            OperationKind.DynamicObjectCreation, OperationKind.FunctionPointerInvocation, OperationKind.EventAssignment,
            OperationKind.Argument, OperationKind.Lock, OperationKind.Await, OperationKind.AddressOf,
            OperationKind.Binary, OperationKind.Unary, OperationKind.Conversion,
            OperationKind.Loop, OperationKind.RecursivePattern, OperationKind.UsingDeclaration, OperationKind.Using,
            OperationKind.With, OperationKind.ImplicitIndexerReference, OperationKind.ListPattern, OperationKind.SlicePattern,
            OperationKind.CollectionExpression, OperationKind.Interpolation, OperationKind.InterpolatedStringAppendFormatted);
        context.RegisterSymbolAction(c =>
        {
            if (c.Symbol is IFieldSymbol { IsStatic:true, IsConst:false, IsReadOnly:false, IsImplicitlyDeclared:false }
                || c.Symbol is IPropertySymbol { IsStatic:true, SetMethod:not null }
                || c.Symbol is IMethodSymbol { IsExtern:true })
                c.ReportDiagnostic(Diagnostic.Create(Block, c.Symbol.Locations.FirstOrDefault(),
                    "Mutable static or external declaration", c.Symbol.ToDisplayString()));
        }, SymbolKind.Property, SymbolKind.Field, SymbolKind.Method);
    }

    static bool Under(string ns, string root) => ns == root || ns.StartsWith(root + ".", StringComparison.Ordinal);
    static bool Forbidden(string ns, string type, string name) =>
        Under(ns,"System.IO") || Under(ns,"System.Net") || Under(ns,"System.Diagnostics") ||
        Under(ns,"Microsoft.EntityFrameworkCore") || Under(ns,"Microsoft.Extensions.Logging") ||
        Under(ns,"Microsoft.AspNetCore") || Under(ns,"System.Data") || Under(ns,"System.Reflection") ||
        Under(ns,"System.Threading") || Under(ns,"System.Runtime.InteropServices") ||
        type is "System.Console" or "System.Random" or "System.Environment" or "System.TimeProvider"
            or "System.Security.Cryptography.RandomNumberGenerator" ||
        type is "System.DateTime" or "System.DateTimeOffset" && name is "Now" or "UtcNow" or "Today" ||
        type == "System.Guid" && name is "NewGuid" or "CreateVersion7" ||
        type == "System.Globalization.CultureInfo" && name.StartsWith("Current", StringComparison.Ordinal) ||
        type == "System.TimeZoneInfo" && name == "Local";

    // Storage that belongs to this call. Writing an out parameter returns a value, and the caller's
    // argument is checked where the call is made.
    static bool IsLocal(IOperation target, ISymbol within) => target switch
    {
        // Outside the constructor itself, a primary constructor parameter is instance state.
        IParameterReferenceOperation { Parameter.ContainingSymbol: IMethodSymbol { MethodKind:MethodKind.Constructor } ctor }
            when !SymbolEqualityComparer.Default.Equals(ctor, within) => false,
        ILocalReferenceOperation { Local.RefKind:RefKind.None } or IDiscardOperation => true,
        IParameterReferenceOperation { Parameter.RefKind:RefKind.None or RefKind.Out } => true,
        IDeclarationExpressionOperation d => IsLocal(d.Expression, within),
        ITupleOperation t => t.Elements.All(e => IsLocal(e, within)),
        _ => false
    };

    // Only a write to storage owned by the new object is local. Even a readonly ref field can
    // write through to caller storage. A nested lambda or local function may run after initialization.
    static bool IsInitialization(IOperation target, ISymbol within)
    {
        if (within is not IMethodSymbol { IsInitOnly:true } ||
            target is not IFieldReferenceOperation
            {
                Field: { IsStatic:false, RefKind:RefKind.None },
                Instance: IInstanceReferenceOperation { ReferenceKind:InstanceReferenceKind.ContainingTypeInstance }
            }) return false;
        for (var p = target.Parent; p != null; p = p.Parent)
            if (p is IAnonymousFunctionOperation or ILocalFunctionOperation) return false;
        return true;
    }

    static void Check(OperationAnalysisContext c)
    {
        var op = c.Operation;
        if (op.Syntax.FirstAncestorOrSelf<Microsoft.CodeAnalysis.CSharp.Syntax.AttributeSyntax>() != null) return;
        void Flag(DiagnosticDescriptor d, string why, string? detail=null) =>
            c.ReportDiagnostic(Diagnostic.Create(d, op.Syntax.GetLocation(), why, detail ?? op.Kind.ToString()));
        foreach (var (method, _) in ImplicitCalls.Of(op)) Classify(method.AssociatedSymbol ?? method);
        foreach (var value in Formatting.Values(op))
            if (value.Doubt != null && !(value.Doubt == Formatting.Culture && PureApi.IsPinned(op))) Flag(Review,value.Doubt);
        if (op is IAssignmentOperation or IIncrementOrDecrementOperation)
        {
            var target = op is IAssignmentOperation a ? a.Target : ((IIncrementOrDecrementOperation)op).Target;
            if (IsLocal(target, c.ContainingSymbol) || op.Parent is IAnonymousObjectCreationOperation) return;
            if (target is IPropertyReferenceOperation { Property.SetMethod.IsInitOnly:true }) return;
            if (target is IFieldReferenceOperation { Field.IsReadOnly:true, Field.IsStatic:false }
                && c.ContainingSymbol is IMethodSymbol { MethodKind:MethodKind.Constructor }) return;
            if (IsInitialization(target, c.ContainingSymbol)) return;
            if (target is ITupleOperation or IDiscardOperation) Flag(Review,"Check destination");
            else Flag(Block,"Non-local write (strict policy)",target.Syntax.ToString());
            return;
        }
        if (op is IArgumentOperation { Parameter.RefKind:RefKind.Out } output && IsLocal(output.Value, c.ContainingSymbol)) return;
        // The compiler creates the handler for an interpolated string argument. Nobody else can see it.
        if (op is IArgumentOperation { Value: IInterpolatedStringHandlerCreationOperation or IInterpolatedStringHandlerArgumentPlaceholderOperation }) return;
        if (op is IArgumentOperation { Parameter.RefKind:RefKind.Ref or RefKind.Out })
        { Flag(Review,"Writable alias"); return; }
        if (op is IEventAssignmentOperation or ILockOperation)
        { Flag(Block,"Event or synchronization"); return; }
        if (op is IAwaitOperation or IAddressOfOperation or IFunctionPointerInvocationOperation ||
            op.Kind.ToString().StartsWith("Dynamic", StringComparison.Ordinal))
        { Flag(Review,"Indirect or asynchronous operation"); return; }

        ISymbol? member = op switch {
            IInvocationOperation i => i.TargetMethod,
            IObjectCreationOperation n => n.Constructor,
            IPropertyReferenceOperation p => p.Property,
            IFieldReferenceOperation f => f.Field,
            IMethodReferenceOperation m => m.Method,
            IBinaryOperation b => b.OperatorMethod,
            IUnaryOperation u => u.OperatorMethod,
            IConversionOperation v => v.OperatorMethod,
            _ => null
        };
        if (member != null) Classify(member);

        void Classify(ISymbol member)
        {
            if (member is IFieldSymbol { IsConst:true }) return;
            var owner = member.ContainingType;
            var ns = owner.ContainingNamespace.ToDisplayString();
            var type = owner.OriginalDefinition.ToDisplayString();
            var display = member.ToDisplayString();
            // Before the namespace rules, which would block Debug.Assert and UnreachableException.
            if (PureApi.IsFailure(member))
            { if (PureApi.Doubt(op,member) is { } custom) Flag(Review,custom,display); return; }
            if (Forbidden(ns,type,member.Name))
            { Flag(Block,"Restricted API",display); return; }
            if (member is IFieldSymbol { IsStatic:true, IsReadOnly:false })
            { Flag(Block,"Mutable global read",display); return; }
            if (op is IPropertyReferenceOperation { Property.Name:"Key" } key && PureApi.IsGrouping(key.Instance)) return;
            if (owner.TypeKind is TypeKind.Interface or TypeKind.Delegate ||
                member.IsAbstract || (member.IsVirtual || member.IsOverride) && !member.IsSealed && !owner.IsSealed)
            { Flag(Review,"Runtime dispatch",display); return; }
            if (PureApi.Known(member))
            { if (PureApi.Doubt(op,member) is { } doubt) Flag(Review,doubt,display); return; }
            if (owner.Name == "DefaultInterpolatedStringHandler" && PureApi.IsPinned(op)) return;
            if (member is IFieldSymbol { IsStatic:true, IsReadOnly:true } field &&
                !field.Type.IsValueType && field.Type.SpecialType != SpecialType.System_String)
            { Flag(Review,"Shared reference",display); return; }
            // Every source body in this compilation is independently analyzed, even unused helpers.
            if (SymbolEqualityComparer.Default.Equals(c.Compilation.Assembly,member.ContainingAssembly)) return;
            if (member is IMethodSymbol { MethodKind:MethodKind.BuiltinOperator }) return;
            if (SymbolEqualityComparer.Default.Equals(owner.ContainingAssembly,
                c.Compilation.GetSpecialType(SpecialType.System_Object).ContainingAssembly))
            {
                if (type is "System.Math" or "System.MathF" ||
                    owner.SpecialType == SpecialType.System_Object && member.Name == ".ctor") return;
            }
            Flag(Review,"Outside analyzed source",display);
        }
    }
}
