using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using CS = Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CH.Architecture;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CoreAnalyzer : DiagnosticAnalyzer
{
    static readonly DiagnosticDescriptor Block = new("FC012", "Forbidden Core operation",
        "{0}: {1}. Pass values to Core and perform effects in Shell", "Architecture", DiagnosticSeverity.Error, true);
    static readonly DiagnosticDescriptor Review = new("FC012U", "Unverified Core operation",
        "{0}: {1}. Inspect the implementation or move the boundary to Shell", "Architecture", DiagnosticSeverity.Warning, true);

    // The same two findings in the output of a source generator. Nobody can fix them in place, so they
    // inform and leave the native build alone. ch-arch reports them per generator and asks for a decision.
    static readonly DiagnosticDescriptor Generated = new("FC012G", "Core operation in generated code",
        "{0} in generated code. {1}", "Architecture", DiagnosticSeverity.Info, true);

    // Only a ch-arch scan passes entity names, and only the scan reads this.
    static readonly DiagnosticDescriptor Entity = new("FC012E", "Entity name in the purity policy",
        "{0}: {1}", "Architecture", DiagnosticSeverity.Info, true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Block, Review, Generated, Entity];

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
                c.ReportDiagnostic(Describe(Block, c.Options, c.Symbol, c.Symbol.Locations.FirstOrDefault(),
                    "Mutable static or external declaration", c.Symbol.ToDisplayString(),
                    category: c.Symbol is IFieldSymbol or IPropertySymbol ? "mutable-static-declaration" : null));
        }, SymbolKind.Property, SymbolKind.Field, SymbolKind.Method);
        context.RegisterSyntaxNodeAction(CheckBase, Microsoft.CodeAnalysis.CSharp.SyntaxKind.ConstructorDeclaration);
        context.RegisterSymbolAction(CheckBase, SymbolKind.NamedType);
        context.RegisterCompilationAction(c =>
        {
            if (!Option(c.Options, "ChArchEntities", out var names)) return;
            foreach (var name in names.Split('|', StringSplitOptions.RemoveEmptyEntries))
            {
                var type = c.Compilation.Assembly.GetTypeByMetadataName(name);
                if (type is null || !IsEntity(type))
                    c.ReportDiagnostic(Diagnostic.Create(Entity, Location.None, name, type is null
                        ? "no top-level class with this name in the project" : "only non-generic classes are supported"));
            }
        });
    }

    static bool Option(AnalyzerOptions options, string name, out string value)
    {
        value = options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue("build_property." + name, out var text) ? text : "";
        return value.Length > 0;
    }

    static bool IsEntity(INamedTypeSymbol type) =>
        type is { TypeKind:TypeKind.Class, IsGenericType:false, IsFileLocal:false, ContainingType:null };

    // The package passes the directory the compiler assigns to generator output, laid out as
    // <generator assembly>/<generator type>/<file>. A header such as <auto-generated> earns nothing,
    // because anyone can type it. Without the property every file is ordinary source.
    static bool FromGenerator(AnalyzerOptions options, SyntaxTree? tree)
    {
        if (tree == null || !Option(options, "ChArchGeneratedPath", out var root) ||
            !tree.FilePath.StartsWith(root, StringComparison.Ordinal)) return false;
        return tree.FilePath[root.Length..].Split('/', '\\') is { Length: >= 3 } parts && parts.All(p => p is not ("" or "." or ".."));
    }

    static Diagnostic Describe(DiagnosticDescriptor d, AnalyzerOptions options, ISymbol owner, Location? location, string why, string detail,
        string? selfType = null, string? identity = null, string? category = null, string? member = null)
    {
        var properties = ImmutableDictionary<string, string?>.Empty;
        if (Option(options, "ChArchBaseline", out var mode) && mode == "true")
            properties = properties.Add("chMember", owner.GetDocumentationCommentId() ?? owner.ToDisplayString())
                .Add("chReason", why).Add("chDetail", identity ?? detail);
        var generated = location != null && FromGenerator(options, location.SourceTree);
        // SARIF display locations honor #line. Use the actual tree for generator provenance
        // and baseline matching, even if the display path is relative or points elsewhere.
        if ((generated || !properties.IsEmpty) && location != null)
        {
            var span = location.GetLineSpan();
            properties = properties.Add("chTree", span.Path)
                .Add("chLine", (span.StartLinePosition.Line + 1).ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Add("chColumn", (span.StartLinePosition.Character + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        if (!generated)
        {
            // Attach the symbol resolved by Roslyn. Keep the baseline identity and message stable.
            if (category != null)
                properties = properties.Add("chCategory", category).Add("chOperation", detail)
                    .Add("chSiteMember", member ?? owner.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat));
            if (selfType != null) properties = properties.Add("chSelfType", selfType);
            return Diagnostic.Create(d, location, Option(options, "ChArchAdvisory", out _) ? DiagnosticSeverity.Info : d.DefaultSeverity,
                null, properties.IsEmpty ? null : properties, why, detail);
        }
        return Diagnostic.Create(Generated, location, properties, d.Id, why + ": " + detail);
    }

    // class Dice : Random { public Dice() { } } seeds itself, but the source does not say so.
    // Judge the call like an explicit : base().
    static void CheckBase(SyntaxNodeAnalysisContext c)
    {
        if (c.SemanticModel.GetDeclaredSymbol(c.Node) is IMethodSymbol { ContainingType.TypeKind: TypeKind.Class } ctor &&
            c.SemanticModel.GetOperation(c.Node) is IConstructorBodyOperation { Initializer: { } body } &&
            body.DescendantsAndSelf().FirstOrDefault(ImplicitCalls.IsBase) is IInvocationOperation call)
            Report(c.Compilation, c.Options, c.ReportDiagnostic, ctor, call.TargetMethod, ImplicitCalls.At(call));
    }

    // class Dice : Random { } and class Dice(int sides) : Random { } have no constructor body.
    static void CheckBase(SymbolAnalysisContext c)
    {
        if (c.Symbol is not INamedTypeSymbol { TypeKind: TypeKind.Class, BaseType: { TypeKind: not TypeKind.Error } parent } type) return;
        var declarations = type.DeclaringSyntaxReferences.Select(r => r.GetSyntax()).OfType<CS.TypeDeclarationSyntax>().ToArray();
        foreach (var ctor in type.InstanceConstructors)
        {
            // Another constructor of the record already reports the same base class.
            if (ImplicitCalls.IsCopy(ctor)) continue;
            if (!ctor.IsImplicitlyDeclared && !ctor.DeclaringSyntaxReferences.Any(r => r.GetSyntax() is CS.TypeDeclarationSyntax) ||
                declarations.Any(d => d.BaseList?.Types.FirstOrDefault() is CS.PrimaryConstructorBaseTypeSyntax)) continue;
            // A generator can add the base class in its own part.
            var named = declarations.FirstOrDefault(d => d.BaseList?.Types.FirstOrDefault() is { } first &&
                SymbolEqualityComparer.Default.Equals(c.Compilation.GetSemanticModel(d.SyntaxTree).GetTypeInfo(first.Type).Type, parent));
            Report(c.Compilation, c.Options, c.ReportDiagnostic, ctor, ImplicitCalls.SynthesizedBase(ctor, c.Compilation),
                named?.Identifier.GetLocation() ?? type.Locations.FirstOrDefault());
        }
    }

    static void Report(Compilation compilation, AnalyzerOptions options, Action<Diagnostic> report, IMethodSymbol ctor, IMethodSymbol? target, Location? at)
    {
        var parent = ctor.ContainingType.BaseType!;
        if (target != null && ImplicitCalls.BuildsCollection(target))
            report(Describe(Review, options, ctor, at, "Collection created for a base constructor", target.ToDisplayString()));
        if (target != null && PureApi.IsSafeBase(target, compilation)) return;
        var forbidden = Forbidden(parent.ContainingNamespace.ToDisplayString(), parent.OriginalDefinition.ToDisplayString(), ".ctor");
        // A base class in this project is analyzed where it is declared.
        if (!forbidden && SymbolEqualityComparer.Default.Equals(parent.ContainingAssembly, compilation.Assembly)) return;
        report(Describe(forbidden ? Block : Review, options, ctor, at, forbidden ? "Restricted API" : "Outside analyzed source",
            (target ?? (ISymbol)parent).ToDisplayString()));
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
    // write through to caller storage.
    static bool IsInitialization(IOperation target, ISymbol within) =>
        within is IMethodSymbol { IsInitOnly:true } &&
        target is IFieldReferenceOperation { Field: { IsStatic:false, RefKind:RefKind.None } } && IsOwnMember(target);

    // new Order { Id = id } and this.Id = id in a constructor fill an object nobody else has yet.
    // Check visits the property reference on its own, so a virtual or external setter still needs review,
    // and a setter body in this compilation is analyzed where it is declared.
    static bool IsConstruction(IOperation op, IOperation target, ISymbol within)
    {
        if (target is not (IPropertyReferenceOperation { Property: { IsStatic:false, RefKind:RefKind.None } }
            or IFieldReferenceOperation { Field: { IsStatic:false, RefKind:RefKind.None } })) return false;
        // The parent must be the new object itself. Inner = { Name = x } writes to an object that already exists.
        if (op.Parent is IObjectOrCollectionInitializerOperation { Parent: IObjectCreationOperation })
            return ((IMemberReferenceOperation)target).Instance is IInstanceReferenceOperation
                { ReferenceKind:InstanceReferenceKind.ImplicitReceiver };
        return within is IMethodSymbol { MethodKind:MethodKind.Constructor } && IsOwnMember(target);
    }

    // A nested lambda or local function may run after the object has been handed out.
    static bool IsOwnMember(IOperation target)
    {
        if (target is not IMemberReferenceOperation { Instance: IInstanceReferenceOperation
            { ReferenceKind:InstanceReferenceKind.ContainingTypeInstance } }) return false;
        for (var p = target.Parent; p != null; p = p.Parent)
            if (p is IAnonymousFunctionOperation or ILocalFunctionOperation) return false;
        return true;
    }

    // Evidence only. The compiler diagnostic remains an error even for an opted-in entity.
    static string? SelfWrite(IOperation target, ISymbol within) =>
        within is IMethodSymbol { MethodKind:MethodKind.Ordinary, IsStatic:false, ContainingType: { } owner } && IsEntity(owner) &&
        IsOwnStorage(target, owner) ? owner.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat) : null;

    // A setter with a body, virtual dispatch and ref returns may write to unrelated storage.
    static bool IsOwnStorage(IOperation target, INamedTypeSymbol owner)
    {
        if (target is not IMemberReferenceOperation { Member: { IsStatic:false } member } || !IsOwnMember(target) ||
            !IsSourceBase(owner, member.ContainingType) || !WritesOnlyTarget(target.Parent)) return false;
        return member switch
        {
            IFieldSymbol { RefKind:RefKind.None } => true,
            IPropertySymbol { IsIndexer:false, IsAbstract:false, IsVirtual:false, IsOverride:false,
                RefKind:RefKind.None, SetMethod:not null } property =>
                property.ContainingType.GetMembers().OfType<IFieldSymbol>().Any(f => f.IsImplicitlyDeclared &&
                    SymbolEqualityComparer.Default.Equals(f.AssociatedSymbol, property)) && IsAutomatic(property.SetMethod) &&
                // POC-14F: an inherited property can combine an automatic setter with a getter body. Changing the value runs it.
                (target.Parent is ISimpleAssignmentOperation || IsAutomatic(property.GetMethod) ||
                 SymbolEqualityComparer.Default.Equals(owner, property.ContainingType)),
            _ => false
        };
    }

    // A C# 14 instance operator changes the object that the target refers to and assigns nothing. An operator or
    // conversion without source here gets no finding of its own, so its write must not be reduced to a review.
    static bool WritesOnlyTarget(IOperation? write)
    {
        var compilation = write?.SemanticModel?.Compilation;
        bool Verified(IMethodSymbol? method) => method == null || method.IsStatic && !method.IsAbstract && !method.IsVirtual &&
            (PureApi.Known(method) || SymbolEqualityComparer.Default.Equals(method.ContainingAssembly, compilation?.Assembly) ||
             method.ContainingType.IsValueType && IsFramework(method.ContainingAssembly));
        // DateTimeOffset, Int128, BigInteger and vectors compute a new value.
        bool IsFramework(IAssemblySymbol assembly) => assembly.Name is "System.Runtime.Numerics" or "System.Numerics.Vectors" ||
            SymbolEqualityComparer.Default.Equals(assembly, compilation?.GetSpecialType(SpecialType.System_Object).ContainingAssembly);
        // Without an operator method, ++ can still run implicit conversions that the operation does not name.
        static bool IsBuiltIn(ITypeSymbol? type) => type switch
        {
            INamedTypeSymbol { OriginalDefinition.SpecialType:SpecialType.System_Nullable_T } n => IsBuiltIn(n.TypeArguments[0]),
            { TypeKind:TypeKind.Enum or TypeKind.Pointer } => true,
            { SpecialType:SpecialType.System_Char or >= SpecialType.System_SByte and <= SpecialType.System_Double
                or SpecialType.System_IntPtr or SpecialType.System_UIntPtr } => true,
            _ => false
        };
        return write switch
        {
            ICompoundAssignmentOperation c => Verified(c.OperatorMethod) && Verified(c.InConversion.MethodSymbol) &&
                Verified(c.OutConversion.MethodSymbol),
            IIncrementOrDecrementOperation i => i.OperatorMethod == null ? IsBuiltIn(i.Target.Type) : Verified(i.OperatorMethod),
            _ => true
        };
    }

    // Storage in a base class of this project belongs to the same instance. The type that contains the
    // method still needs its own approval. A base in another assembly has no source to verify.
    static bool IsSourceBase(INamedTypeSymbol owner, INamedTypeSymbol declaring)
    {
        if (!SymbolEqualityComparer.Default.Equals(owner.ContainingAssembly, declaring.ContainingAssembly)) return false;
        for (var type = owner; type != null; type = type.BaseType)
            if (SymbolEqualityComparer.Default.Equals(type, declaring)) return true;
        return false;
    }

    // The defining part of a partial property has no body even when the other part has one.
    static bool IsAutomatic(IMethodSymbol? accessor) => accessor?.DeclaringSyntaxReferences is [var reference] &&
        reference.GetSyntax() is Microsoft.CodeAnalysis.CSharp.Syntax.AccessorDeclarationSyntax { Body:null, ExpressionBody:null,
            Parent.Parent: Microsoft.CodeAnalysis.CSharp.Syntax.BasePropertyDeclarationSyntax property } &&
        !property.Modifiers.Any(m => m.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.PartialKeyword));

    // Say what a write reaches. This describes the target and never changes the verdict.
    static string WriteKind(IOperation target, ISymbol within)
    {
        if (within.ContainingType is { } owner && IsOwnStorage(target, owner)) return SymbolEqualityComparer.Default.Equals(
            ((IMemberReferenceOperation)target).Member.ContainingType, owner) ? "self-write" : "inherited-write";
        // Follow the target back to where it starts. A struct field is part of the object that holds it,
        // while a property, an array or a class reference leads to another object.
        var outside = target.Parent is ICompoundAssignmentOperation { OperatorMethod.IsStatic:false }
            or IIncrementOrDecrementOperation { OperatorMethod.IsStatic:false } && target.Type?.IsValueType != true;
        for (var at = target; ;)
        {
            var from = at switch
            {
                IMemberReferenceOperation { Member.IsStatic:true } => null,
                IMemberReferenceOperation m => m.Instance,
                IArrayElementReferenceOperation a => a.ArrayReference,
                IInlineArrayAccessOperation a => a.Instance,
                IImplicitIndexerReferenceOperation i => i.Instance,
                IInvocationOperation i => i.Instance,
                IConversionOperation { OperatorMethod:null } c => c.Operand,
                IParenthesizedOperation p => p.Operand,
                IConditionalAccessInstanceOperation => Receiver(at),
                _ => null
            };
            switch (at)
            {
                case IMemberReferenceOperation { Member.IsStatic:true }: return "static-write";
                case IInstanceReferenceOperation { ReferenceKind:InstanceReferenceKind.ContainingTypeInstance }:
                // Outside the constructor itself, a primary constructor parameter is instance state.
                case IParameterReferenceOperation { Parameter.ContainingSymbol: IMethodSymbol { MethodKind:MethodKind.Constructor } ctor }
                    when !SymbolEqualityComparer.Default.Equals(ctor, within):
                    return outside || at != target && at is IParameterReferenceOperation { Type.IsValueType:false } ? "member-object-write" : "own-member-write";
            }
            if (from == null) return "other-object-write";
            if (at != target && at is not (IConversionOperation or IParenthesizedOperation or IConditionalAccessInstanceOperation
                    or IInlineArrayAccessOperation { Type.IsValueType:true } or IFieldReferenceOperation { Type.IsValueType:true }) ||
                at == target && at is IArrayElementReferenceOperation or IImplicitIndexerReferenceOperation) outside = true;
            at = from;
        }
    }

    // The object before ?. in a conditional access.
    static IOperation? Receiver(IOperation instance)
    {
        for (IOperation child = instance, p = instance.Parent!; p != null; child = p, p = p.Parent!)
            if (p is IConditionalAccessOperation access && access.WhenNotNull == child) return access.Operation;
        return null;
    }

    // Only actual reads and invocations of framework symbols qualify. In
    // particular a method group, Random.Shared or a constructor is not a draw.
    static string? RestrictedCategory(OperationAnalysisContext context, ISymbol member)
    {
        var dateTime = context.Compilation.GetSpecialType(SpecialType.System_DateTime);
        var framework = dateTime.ContainingAssembly;
        var type = member.ContainingType;
        if (context.Operation is IPropertyReferenceOperation property &&
            member is IPropertySymbol { IsStatic: true, Name: "Now" or "UtcNow" or "Today" } &&
            SymbolEqualityComparer.Default.Equals(member, property.Property) &&
            (SymbolEqualityComparer.Default.Equals(type, dateTime) ||
             SymbolEqualityComparer.Default.Equals(type, framework.GetTypeByMetadataName("System.DateTimeOffset"))))
            return "clock-read";
        if (context.Operation is not IInvocationOperation call ||
            !SymbolEqualityComparer.Default.Equals(member, call.TargetMethod)) return null;
        if (member.Name is "NewGuid" or "CreateVersion7" &&
            SymbolEqualityComparer.Default.Equals(type, framework.GetTypeByMetadataName("System.Guid")))
            return "id-generation";
        if (member.Name is "Next" or "NextInt64" or "NextSingle" or "NextDouble" or "NextBytes" &&
            SymbolEqualityComparer.Default.Equals(type, framework.GetTypeByMetadataName("System.Random")))
            return "randomness";
        return null;
    }

    // Keep the original owner for policy and baseline identity. The guidance also
    // identifies nested functions, whose bodies can execute long after the caller.
    static string? SiteMember(OperationAnalysisContext context)
    {
        var nested = "";
        for (var parent = context.Operation.Parent; parent != null; parent = parent.Parent)
        {
            if (parent is INameOfOperation) return null;
            // Quoted lambdas describe an expression. A provider may translate the
            // property instead of invoking the CLR getter at all.
            if (parent is IConversionOperation { Type: INamedTypeSymbol { MetadataName: "Expression`1" } target } &&
                SymbolEqualityComparer.Default.Equals(target.OriginalDefinition,
                    context.Compilation.GetTypeByMetadataName("System.Linq.Expressions.Expression`1"))) return null;
            if (parent is ILocalFunctionOperation local) nested = " / " + local.Symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat) + nested;
            if (parent is IAnonymousFunctionOperation) nested = " / anonymous function" + nested;
        }
        return context.ContainingSymbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat) + nested;
    }

    // Only the storage read is transparent. The receiver is visited independently.
    static bool TupleRead(IOperation op)
    {
        if (op is not IFieldReferenceOperation { Field: { IsStatic:false, CorrespondingTupleField:not null,
                ContainingType.IsTupleType:true } }) return false;
        // Roslyn represents "return ref" as a return of the field itself.
        // Inspect the immediate syntax (including parentheses) before treating it as data.
        var expression = op.Syntax;
        while (expression.Parent is Microsoft.CodeAnalysis.CSharp.Syntax.ParenthesizedExpressionSyntax parens)
            expression = parens;
        if (expression.Parent is Microsoft.CodeAnalysis.CSharp.Syntax.RefExpressionSyntax) return false;
        while (op.Parent is ITupleOperation or IParenthesizedOperation) op = op.Parent;
        return op.Parent switch
        {
            IAssignmentOperation a => a.Target != op && a is not ISimpleAssignmentOperation { IsRef:true },
            IIncrementOrDecrementOperation or IAddressOfOperation => false,
            IArgumentOperation { Parameter.RefKind:RefKind.Ref or RefKind.Out } => false,
            IVariableInitializerOperation { Parent: IVariableDeclaratorOperation { Symbol.RefKind:not RefKind.None } } => false,
            _ => true
        };
    }

    static void Check(OperationAnalysisContext c)
    {
        var op = c.Operation;
        if (op.Syntax.FirstAncestorOrSelf<Microsoft.CodeAnalysis.CSharp.Syntax.AttributeSyntax>() != null) return;
        void Flag(DiagnosticDescriptor d, string why, string? detail=null, string? category=null)
        {
            var site = category == null ? null : SiteMember(c);
            c.ReportDiagnostic(Describe(d, c.Options, c.ContainingSymbol, op.Syntax.GetLocation(), why,
                detail ?? op.Kind.ToString(), category: site == null ? null : category, member: site));
        }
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
            if (IsInitialization(target, c.ContainingSymbol) || IsConstruction(op, target, c.ContainingSymbol)) return;
            if (target is ITupleOperation or IDiscardOperation) Flag(Review,"Check destination");
            else
            {
                var self = SelfWrite(target, c.ContainingSymbol);
                var site = SiteMember(c);
                c.ReportDiagnostic(Describe(Block, c.Options, c.ContainingSymbol, op.Syntax.GetLocation(),
                    "Non-local write (strict policy)", target.Syntax.ToString(), self,
                    // Tokens only, so that indentation, line endings and comments do not change the baseline identity.
                    string.Join(" ", target.Syntax.DescendantTokens().Select(t => t.Text)),
                    site == null ? null : WriteKind(target, c.ContainingSymbol), site));
            }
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
            if (member is IFieldSymbol { IsConst:true } || TupleRead(op)) return;
            if (op is IInvocationOperation { TargetMethod: { Name:"ToString", IsStatic:false,
                    Arity:0, Parameters.Length:0, ReturnType.SpecialType:SpecialType.System_String } } &&
                SymbolEqualityComparer.Default.Equals(member.ContainingType, c.Compilation.GetTypeByMetadataName("System.Guid")) &&
                SymbolEqualityComparer.Default.Equals(member.ContainingAssembly,
                    c.Compilation.GetSpecialType(SpecialType.System_Object).ContainingAssembly)) return;
            var owner = member.ContainingType;
            var ns = owner.ContainingNamespace.ToDisplayString();
            var type = owner.OriginalDefinition.ToDisplayString();
            var display = member.ToDisplayString();
            // Before the namespace rules, which would block Debug.Assert and UnreachableException.
            if (PureApi.IsFailure(member))
            { if (PureApi.Doubt(op,member) is { } custom) Flag(Review,custom,display); return; }
            if (Forbidden(ns,type,member.Name))
            {
                Flag(Block, "Restricted API", display, RestrictedCategory(c, member));
                return;
            }
            if (member is IFieldSymbol { IsStatic:true, IsReadOnly:false })
            { Flag(Block,"Mutable global read",display,"mutable-global-state"); return; }
            if (op is IPropertyReferenceOperation { Property.Name:"Key" } key && PureApi.IsGrouping(key.Instance)) return;
            if (owner.TypeKind is TypeKind.Interface or TypeKind.Delegate ||
                member.IsAbstract || (member.IsVirtual || member.IsOverride) && !member.IsSealed && !owner.IsSealed)
            {
                // The existing policy also flags base.M() and concrete static interface
                // methods. Their targets are fixed, so don't suggest tracing dispatch.
                var dispatch = op is IInvocationOperation callSite &&
                    SymbolEqualityComparer.Default.Equals(callSite.TargetMethod, member) &&
                    (callSite.IsVirtual || callSite.TargetMethod.MethodKind == MethodKind.DelegateInvoke ||
                     callSite.ConstrainedToType != null);
                Flag(Review, "Runtime dispatch", display, dispatch ? "unresolved-call" : null);
                return;
            }
            if (member is IMethodSymbol list && ListOwnership.IsList(list, c.Compilation))
            {
                if (ListOwnership.Fresh(list) && op is IObjectCreationOperation or IInvocationOperation or
                    ICollectionExpressionOperation { Elements.Length:0 }) return;
                if (op is IInvocationOperation call && ListOwnership.Mutates(list))
                {
                    var origin = ListOwnership.Of(call, c.Compilation);
                    if (origin == ListOwnership.Origin.External) Flag(Block,"External collection mutation",display,"external-mutation");
                    if (origin == ListOwnership.Origin.Unknown || !ListOwnership.Simple(call))
                        Flag(Review,"Unverified collection ownership or callback",display);
                    return;
                }
                if (op is IInvocationOperation read && ListOwnership.Simple(read)) return;
            }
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
                    member is IMethodSymbol made && PureApi.IsEmptyBase(made, c.Compilation)) return;
            }
            Flag(Review,"Outside analyzed source",display);
        }
    }
}
