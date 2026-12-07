// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using NetWasm.Compiler.Core;
using NetWasm.Compiler.Core.Types;
using NetWasm.Compiler.Metadata;

namespace NetWasm.Compiler.Analysis.Reachability;

internal interface IRouteTypeRoots
{
    // The page, its public constructors, and the members the renderer's property activator enumerates: the
    // component's own and inherited properties ([Inject]-able services among them). RouteView opens a page by its
    // run-time Type, so no statically named component keeps them for it.
    IEnumerable<(CliTypeIdentity Type, ImmutableArray<MethodInstanceModel> Constructors,
        ImmutableArray<MethodInstanceModel> Members)> Read();
}

// Blazor's RouteTableFactory scans AppAssembly.ExportedTypes and keeps the IComponent types carrying [Route]. In a
// closed-world program those pages are often named nowhere, so the runtime assembly omits them and the route table is
// empty. Keep every public component type that declares a route, with its public constructors, from the metadata the
// compiler already has.
internal sealed class RouteTypeRoots(
    MetadataCompilationSnapshot metadata,
    ITypeFinder types,
    ITypeDefinitionResolver definitions,
    ITypeIdentityResolver identities,
    ITypeRelationshipClassifier relationships,
    IMethodRepository methods,
    IMethodInstanceResolver instances,
    MemberAccessAttributeReader attributes,
    DynamicallyAccessedMemberRoots accessedMembers) : IRouteTypeRoots
{
    private const string RouteAttribute = "Microsoft.AspNetCore.Components.RouteAttribute";
    private const string ComponentInterface = "Microsoft.AspNetCore.Components.IComponent";

    private CliTypeIdentity? _component;
    private bool _resolved;
    private ImmutableArray<(CliTypeIdentity Type, ImmutableArray<MethodInstanceModel> Constructors,
        ImmutableArray<MethodInstanceModel> Members)> _routes;

    public IEnumerable<(CliTypeIdentity Type, ImmutableArray<MethodInstanceModel> Constructors,
        ImmutableArray<MethodInstanceModel> Members)> Read()
    {
        if (_routes.IsDefault)
        {
            _routes = ReadCore().ToImmutableArray();
        }
        return _routes;
    }

    private IEnumerable<(CliTypeIdentity Type, ImmutableArray<MethodInstanceModel> Constructors,
        ImmutableArray<MethodInstanceModel> Members)> ReadCore()
    {
        if (Component() is not { } component)
        {
            yield break;
        }
        foreach (var assembly in metadata.Assemblies)
        {
            foreach (var definition in assembly.Types.Values)
            {
                if (definition.IsValueType || definition.IsInterface || definition.IsAbstract ||
                    (definition.Attributes & 0x7) == 0 ||
                    !attributes.ReadType(definition, RouteAttribute).Any())
                {
                    continue;
                }
                CliTypeIdentity type;
                try
                {
                    type = identities.GetTypeIdentity(definition.Key);
                }
                catch (CompilerException)
                {
                    continue;
                }
                TypeRelationship relation;
                try
                {
                    relation = relationships.Classify(type, component);
                }
                catch (CompilerException)
                {
                    continue;
                }
                if (!relation.IsAssignmentCompatible)
                {
                    continue;
                }
                var context = new CliGenericContext(type.TypeArguments, []);
                var resolved = definitions.ResolveTypeIdentity(type);
                var constructors = ImmutableArray.CreateBuilder<MethodInstanceModel>();
                foreach (var key in resolved.Methods)
                {
                    var method = methods.GetMethod(key);
                    if (method.Name == ".ctor" && !method.IsStatic && method.IsPublic)
                    {
                        constructors.Add(instances.ResolveMethodInstance(
                            key.Assembly, key.MetadataToken, method.Name, 0, context));
                    }
                }
                if (constructors.Count > 0)
                {
                    var members = accessedMembers.Read(
                        DynamicallyAccessedMemberTypes.PublicProperties |
                        DynamicallyAccessedMemberTypes.NonPublicProperties, type);
                    yield return (type, constructors.ToImmutable(), members);
                }
            }
        }
    }

    private CliTypeIdentity? Component()
    {
        if (_resolved)
        {
            return _component;
        }
        _resolved = true;
        try
        {
            _component = identities.GetTypeIdentity(types.FindType(ComponentInterface).Key);
        }
        catch (CompilerException)
        {
        }
        return _component;
    }
}
