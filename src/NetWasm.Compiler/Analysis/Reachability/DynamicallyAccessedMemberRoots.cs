// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection.Metadata;
using NetWasm.Compiler.Core;
using NetWasm.Compiler.Metadata;

namespace NetWasm.Compiler.Analysis.Reachability;

// Strategy: the trimming annotations name the properties, constructors and methods a reachable method reaches through
// reflection, as ILLink keeps them for trimmed and Native AOT applications:
//
// - [DynamicallyAccessedMembers] on a generic parameter of a reachable method or of its declaring type, for the closed
//   type argument the instance has (OpenComponent<[DynamicallyAccessedMembers(All)] TComponent> keeps each component
//   type's properties), and
// - [DynamicDependency(DynamicallyAccessedMemberTypes, Type)] on a reachable method, and the name-based forms
//   [DynamicDependency(string memberSignature, Type)] and [DynamicDependency(string memberSignature)], whose
//   type defaults to the attributed method's declaring type (Blazor keeps its JS interop entry points this way).
//
// The result is a method descriptor for each named member: one accessor of each property, which MemberDescriptorPlanner
// extends to the property and both its accessors, and each constructor and method. A property is named by the flags
// when its accessors' visibility is: public when either accessor is public, as .NET's GetProperties(BindingFlags.Public)
// finds it. The properties and methods a type inherits are named with it, as DynamicallyAccessedMemberTypes keeps a base
// type's members; constructors are the type's own. A generic method definition is not kept: it has no instance.
internal sealed class DynamicallyAccessedMemberRoots(
    MetadataCompilationSnapshot metadata,
    ITypeDefinitionResolver definitions,
    IMethodInstanceResolver methods,
    IBaseTypeResolver baseTypes,
    IMethodRepository methodDefinitions,
    MemberAccessAttributeReader attributes,
    ICustomAttributeValueDecoder values) : IDynamicallyAccessedMemberRoots
{
    private const string DependencyAttribute = "System.Diagnostics.CodeAnalysis.DynamicDependencyAttribute";
    private const string AccessedMembersAttribute = "System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembersAttribute";
    private const DynamicallyAccessedMemberTypes PropertyFlags =
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.NonPublicProperties;
    private const DynamicallyAccessedMemberTypes ConstructorFlags =
        DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicConstructors |
        DynamicallyAccessedMemberTypes.NonPublicConstructors;
    private const DynamicallyAccessedMemberTypes MethodFlags =
        DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods;
    private const DynamicallyAccessedMemberTypes MemberFlags = PropertyFlags | ConstructorFlags | MethodFlags;

    private readonly ILookup<EntityKey, PropertyDefinitionModel> _properties = metadata.Assemblies
        .SelectMany(assembly => assembly.Properties.Values)
        .ToLookup(property => property.DeclaringType);
    private readonly ConcurrentDictionary<EntityKey, ImmutableArray<Dependency>> _dependencies = new();
    private readonly ConcurrentDictionary<EntityKey, ImmutableArray<DynamicallyAccessedMemberTypes>> _methodParameters = new();
    private readonly ConcurrentDictionary<EntityKey, ImmutableArray<DynamicallyAccessedMemberTypes>> _typeParameters = new();
    private readonly ConcurrentDictionary<(DynamicallyAccessedMemberTypes, CliTypeIdentity), ImmutableArray<MethodInstanceModel>>
        _accessors = new();
    private readonly ConcurrentDictionary<(string, CliTypeIdentity), ImmutableArray<MethodInstanceModel>>
        _namedAccessors = new();

    // One accessor of each property the reachable method instance names through its annotations.
    public IEnumerable<MethodInstanceModel> Read(MethodInstanceModel method)
    {
        foreach (var dependency in Dependencies(method.Definition))
        {
            // A name-based dependency without a type names a member of the attributed method's own declaring type.
            var type = dependency.Type ?? method.DeclaringType;
            var accessors = dependency.Name is { } name
                ? NamedAccessors(name, type)
                : Accessors(dependency.Flags, type);
            foreach (var accessor in accessors)
            {
                yield return accessor;
            }
        }
        foreach (var accessor in Arguments(MethodParameters(method.Definition), method.MethodArguments)
            .Concat(Arguments(TypeParameters(method.DeclaringType), method.DeclaringType.TypeArguments)))
        {
            yield return accessor;
        }
    }

    // The members a Type value must keep when it reaches this sink: the same resolution the generic-parameter and
    // [DynamicDependency] forms use.
    public ImmutableArray<MethodInstanceModel> Read(DynamicallyAccessedMemberTypes flags, CliTypeIdentity type) =>
        Accessors(flags, type);

    // Each method parameter's [DynamicallyAccessedMembers], in signature order (none is zero).
    public ImmutableArray<DynamicallyAccessedMemberTypes> MethodParameterFlags(MethodInstanceModel method)
    {
        var parameters = attributes.ReadMethodParameters(method.Definition, AccessedMembersAttribute);
        return parameters.IsDefaultOrEmpty
            ? []
            : [.. parameters.Select(Flags)];
    }

    public DynamicallyAccessedMemberTypes FieldFlags(FieldDefinitionModel field) =>
        Flags(attributes.ReadField(field, AccessedMembersAttribute));

    public DynamicallyAccessedMemberTypes PropertyMemberFlags(PropertyDefinitionModel property) =>
        Flags(attributes.ReadProperty(property, AccessedMembersAttribute));

    // The properties a type declares, for a reflective setter's Type-typed parameters (Blazor's component parameters).
    public ImmutableArray<PropertyDefinitionModel> Properties(CliTypeIdentity type)
    {
        if (type.Shape is not (CliTypeShape.Named or CliTypeShape.GenericInstantiation) ||
            type.ContainsGenericParameters)
        {
            return [];
        }
        var declaration = definitions.ResolveTypeIdentity(type);
        return [.. _properties[declaration.Key]];
    }

    // A property's annotation applies to the Type value a reflective setter stores, so a call to the setter is a sink.
    public DynamicallyAccessedMemberTypes SetterParameterFlags(EntityKey setter)
    {
        var properties = _propertiesBySetter.Value;
        return properties.TryGetValue(setter, out var found) ? PropertyMemberFlags(found) : default;
    }

    private readonly Lazy<Dictionary<EntityKey, PropertyDefinitionModel>> _propertiesBySetter = new(() =>
    {
        var map = new Dictionary<EntityKey, PropertyDefinitionModel>();
        foreach (var property in metadata.Assemblies.SelectMany(assembly => assembly.Properties.Values))
        {
            if (property.Setter is { } key)
            {
                map[key] = property;
            }
        }
        return map;
    });

    private DynamicallyAccessedMemberTypes Flags(ImmutableArray<CustomAttributeDescriptor> attributes)
    {
        foreach (var attribute in attributes)
        {
            if (attribute.AttributeType.FullName != AccessedMembersAttribute)
            {
                continue;
            }
            var arguments = values.Decode(attribute).FixedArguments;
            if (arguments.Length == 1 && arguments[0].Value is int value)
            {
                return (DynamicallyAccessedMemberTypes)value;
            }
        }
        return default;
    }

    private IEnumerable<MethodInstanceModel> Arguments(ImmutableArray<DynamicallyAccessedMemberTypes> parameters,
        ImmutableArray<CliTypeIdentity> arguments)
    {
        for (var index = 0; index < parameters.Length && index < arguments.Length; index++)
        {
            foreach (var accessor in Accessors(parameters[index], arguments[index]))
            {
                yield return accessor;
            }
        }
    }

    private ImmutableArray<Dependency> Dependencies(MethodDefinitionModel method) =>
        _dependencies.GetOrAdd(method.Key, _ => [.. attributes.ReadMethod(method, DependencyAttribute)
            .Where(attribute => attribute.AttributeType.FullName == DependencyAttribute)
            .Select(attribute => values.Decode(attribute).FixedArguments)
            .Select(Parse)
            .Where(dependency => dependency is not null)
            .Select(dependency => dependency!.Value)]);

    // The flags form names members by kind; the name forms name one member, optionally with a parameter list whose
    // count narrows the overloads and whose type is the annotated type when the attribute has none. A dependency of
    // none of these shapes is ignored, as the runtime attribute reader would reject it.
    private static Dependency? Parse(ImmutableArray<CustomAttributeTypedArgument<CliTypeIdentity>> arguments) => arguments switch
    {
        [{ Value: int flags }, { Value: CliTypeIdentity type }] => new((DynamicallyAccessedMemberTypes)flags, null, type),
        [{ Value: string name }, { Value: CliTypeIdentity type }] => new(default, name, type),
        [{ Value: string name }] => new(default, name, null),
        _ => null,
    };

    private readonly record struct Dependency(
        DynamicallyAccessedMemberTypes Flags, string? Name, CliTypeIdentity? Type);

    private ImmutableArray<DynamicallyAccessedMemberTypes> MethodParameters(MethodDefinitionModel method) =>
        _methodParameters.GetOrAdd(method.Key, _ => Flags(attributes.ReadMethodGenericParameters(method, AccessedMembersAttribute)));

    private ImmutableArray<DynamicallyAccessedMemberTypes> TypeParameters(CliTypeIdentity type)
    {
        if (type.TypeArguments.IsDefaultOrEmpty)
        {
            return [];
        }
        var definition = definitions.ResolveTypeIdentity(type);
        return _typeParameters.GetOrAdd(definition.Key,
            _ => Flags(attributes.ReadTypeGenericParameters(definition, AccessedMembersAttribute)));
    }

    // Each generic parameter's annotation, or none.
    private ImmutableArray<DynamicallyAccessedMemberTypes> Flags(
        ImmutableArray<ImmutableArray<CustomAttributeDescriptor>> parameters) =>
        parameters.All(parameter => parameter.IsEmpty)
            ? []
            : [.. parameters.Select(parameter => parameter
                .Where(attribute => attribute.AttributeType.FullName == AccessedMembersAttribute)
                .Select(attribute => values.Decode(attribute).FixedArguments)
                .Where(arguments => arguments.Length == 1 && arguments[0].Value is int)
                .Aggregate(default(DynamicallyAccessedMemberTypes),
                    (flags, arguments) => flags | (DynamicallyAccessedMemberTypes)(int)arguments[0].Value!))];

    private ImmutableArray<MethodInstanceModel> Accessors(DynamicallyAccessedMemberTypes flags, CliTypeIdentity type)
    {
        var members = flags & MemberFlags;
        // An open generic definition, as [DynamicDependency(..., typeof(Task<>))] names, has no members to instantiate.
        if (members == 0 || type.ContainsGenericParameters ||
            type.Shape is not (CliTypeShape.Named or CliTypeShape.GenericInstantiation) ||
            definitions.ResolveTypeIdentity(type).GenericArity != (type.TypeArguments.IsDefault ? 0 : type.TypeArguments.Length))
        {
            return [];
        }
        return _accessors.GetOrAdd((members, type), _ => [.. Resolve(members, type)]);
    }

    private ImmutableArray<MethodInstanceModel> NamedAccessors(string signature, CliTypeIdentity type)
    {
        // An open generic definition has no members to instantiate, as for the flags form.
        if (type.ContainsGenericParameters ||
            type.Shape is not (CliTypeShape.Named or CliTypeShape.GenericInstantiation) ||
            definitions.ResolveTypeIdentity(type).GenericArity != (type.TypeArguments.IsDefault ? 0 : type.TypeArguments.Length))
        {
            return [];
        }
        var (name, parameterCount) = ParseSignature(signature);
        return _namedAccessors.GetOrAdd((signature, type), _ => [.. ResolveNamed(name, parameterCount, type)]);
    }

    // A member signature is a name, optionally followed by its parameter list: "Name(T1,T2)". #ctor names the
    // constructors. The list is only a count here, so an overload with another parameter type of that count is kept
    // too, as a loose match ILLink's trimming would refine.
    private static (string Name, int? ParameterCount) ParseSignature(string signature)
    {
        var open = signature.IndexOf('(');
        if (open < 0)
        {
            return (signature.Trim(), null);
        }
        var close = signature.LastIndexOf(')');
        var parameters = signature[(open + 1)..(close > open ? close : signature.Length)].Trim();
        var count = parameters.Length == 0 ? 0 : parameters.Count(character => character == ',') + 1;
        return (signature[..open].Trim(), count);
    }

    private IEnumerable<MethodInstanceModel> ResolveNamed(string name, int? parameterCount, CliTypeIdentity type)
    {
        for (CliTypeIdentity? owner = type; owner is not null; owner = baseTypes.Resolve(owner))
        {
            var context = new CliGenericContext(owner.TypeArguments, []);
            var declaration = definitions.ResolveTypeIdentity(owner);
            foreach (var key in declaration.Methods)
            {
                var method = methodDefinitions.GetMethod(key);
                if (method.GenericArity != 0 || method.Name == ".cctor")
                {
                    continue;
                }
                var matches = name == "#ctor"
                    ? owner == type && method.Name == ".ctor" && !method.IsStatic
                    : method.Name == name && method.Name != ".ctor" && (owner == type || !method.IsPrivate);
                if (!matches || parameterCount is { } count && method.Signature.ParameterTypes.Length != count)
                {
                    continue;
                }
                yield return methods.ResolveMethodInstance(key.Assembly, key.MetadataToken, method.Name, 0, context);
            }
            if (name == "#ctor")
            {
                continue;
            }
            foreach (var property in _properties[declaration.Key])
            {
                if (property.Name != name)
                {
                    continue;
                }
                if ((Accessor(property.Getter) ?? Accessor(property.Setter)) is { } accessor)
                {
                    yield return accessor;
                }

                MethodInstanceModel? Accessor(EntityKey? key) => key is { } entity
                    ? methods.ResolveMethodInstance(entity.Assembly, entity.MetadataToken, property.Name, 0, context)
                    : null;
            }
        }
    }

    private IEnumerable<MethodInstanceModel> Resolve(DynamicallyAccessedMemberTypes members, CliTypeIdentity type)
    {
        var properties = members & PropertyFlags;
        for (CliTypeIdentity? owner = type; owner is not null; owner = baseTypes.Resolve(owner))
        {
            var context = new CliGenericContext(owner.TypeArguments, []);
            var declaration = definitions.ResolveTypeIdentity(owner);
            foreach (var key in declaration.Methods)
            {
                var method = methodDefinitions.GetMethod(key);
                if (method.GenericArity != 0 || method.Name == ".cctor" || !Named(method))
                {
                    continue;
                }
                yield return methods.ResolveMethodInstance(key.Assembly, key.MetadataToken, method.Name, 0, context);
            }
            foreach (var property in properties == 0 ? Enumerable.Empty<PropertyDefinitionModel>() : _properties[declaration.Key])
            {
                var getter = Accessor(property.Getter);
                var setter = Accessor(property.Setter);
                var visibility = getter?.Definition.IsPublic == true || setter?.Definition.IsPublic == true
                    ? DynamicallyAccessedMemberTypes.PublicProperties
                    : DynamicallyAccessedMemberTypes.NonPublicProperties;
                if ((properties & visibility) != 0 && (getter ?? setter) is { } accessor)
                {
                    yield return accessor;
                }

                MethodInstanceModel? Accessor(EntityKey? key) => key is { } entity
                    ? methods.ResolveMethodInstance(entity.Assembly, entity.MetadataToken, property.Name, 0, context)
                    : null;
            }

            // A constructor of the annotated type itself, or a method of it or a base, that the flags name.
            bool Named(MethodDefinitionModel method) => method.Name == ".ctor"
                ? owner == type && !method.IsStatic &&
                  ((members & DynamicallyAccessedMemberTypes.NonPublicConstructors) != 0 && !method.IsPublic ||
                   (members & DynamicallyAccessedMemberTypes.PublicConstructors) == DynamicallyAccessedMemberTypes.PublicConstructors &&
                   method.IsPublic ||
                   (members & DynamicallyAccessedMemberTypes.PublicParameterlessConstructor) != 0 && method.IsPublic &&
                   method.Signature.ParameterTypes.IsEmpty)
                : (members & (method.IsPublic
                    ? DynamicallyAccessedMemberTypes.PublicMethods
                    : DynamicallyAccessedMemberTypes.NonPublicMethods)) != 0 &&
                  // A base type's private methods are not its derived type's.
                  (owner == type || !method.IsPrivate);
        }
    }
}
