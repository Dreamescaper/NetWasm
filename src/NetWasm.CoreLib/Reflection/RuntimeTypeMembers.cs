// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace System.Reflection;

// Type.GetProperties over the property descriptors the program keeps: the ones trimming annotations name
// ([DynamicallyAccessedMembers], [DynamicDependency]) and the ones an expression tree names. A property the program
// does not keep is not found, as on a trimmed .NET application.
internal static class RuntimeTypeMembers
{
    // One accessor of each kept property the type itself declares. The compiler replaces this body
    // (RuntimeTypeMemberTableReducer) with a switch over the types that declare kept properties; this one answers a
    // program that keeps none.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static MethodBase[] DeclaredPropertyAccessors(Type type) => new MethodBase[0];

    // The kept property's own custom attributes, newly constructed, keyed by the accessor DeclaredPropertyAccessors
    // lists for it (its getter, or its setter when it has none); null when one of them cannot be constructed. The
    // compiler replaces this body (RuntimeTypeMemberTableReducer) as it does DeclaredPropertyAccessors'.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static Attribute[]? DeclaredPropertyAttributes(MethodBase accessor) => new Attribute[0];

    internal static Attribute[] GetAttributes(RuntimePropertyInfo property)
    {
        MethodBase accessor = (MethodBase?)property.Getter ?? property.Setter ??
            throw new InvalidOperationException("A property descriptor has no accessor.");
        return DeclaredPropertyAttributes(accessor) ?? throw new PlatformNotSupportedException(
            "An attribute of property '" + property.Name + "' cannot be constructed on NetWasm.");
    }

    internal static Attribute[] GetMany(RuntimePropertyInfo property, Type attributeType)
    {
        var selected = new List<Attribute>();
        foreach (Attribute attribute in GetAttributes(property))
        {
            if (attributeType.IsInstanceOfType(attribute))
            {
                selected.Add(attribute);
            }
        }
        return selected.ToArray();
    }

    internal static T[] GetMany<T>(RuntimePropertyInfo property) where T : Attribute
    {
        var selected = new List<T>();
        foreach (Attribute attribute in GetAttributes(property))
        {
            if (attribute is T match)
            {
                selected.Add(match);
            }
        }
        return selected.ToArray();
    }

    internal static Attribute? GetOne(RuntimePropertyInfo property, Type attributeType) =>
        Single(GetMany(property, attributeType));

    internal static T? GetOne<T>(RuntimePropertyInfo property) where T : Attribute =>
        Single(GetMany<T>(property));

    internal static bool IsDefined(RuntimePropertyInfo property, Type attributeType)
    {
        foreach (Attribute attribute in GetAttributes(property))
        {
            if (attributeType.IsInstanceOfType(attribute))
            {
                return true;
            }
        }
        return false;
    }

    private static T? Single<T>(T[] matches) where T : Attribute => matches.Length switch
    {
        0 => null,
        1 => matches[0],
        _ => throw new AmbiguousMatchException(),
    };

    internal static PropertyInfo[] GetProperties(Type type, BindingFlags bindingAttr)
    {
        var properties = new List<PropertyInfo>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (Type? owner = type; owner is not null; owner = owner.BaseType)
        {
            bool declared = owner == type;
            foreach (MethodBase accessor in DeclaredPropertyAccessors(owner))
            {
                var property = ((RuntimeMethodInfo)accessor).Property!;
                if (Matches(property, bindingAttr, declared) && names.Add(property.Name))
                {
                    properties.Add(property);
                }
            }
            if ((bindingAttr & BindingFlags.DeclaredOnly) != 0)
            {
                break;
            }
        }
        return properties.ToArray();
    }

    internal static PropertyInfo? GetProperty(Type type, string name, BindingFlags bindingAttr)
    {
        ArgumentNullException.ThrowIfNull(name);
        var comparison = (bindingAttr & BindingFlags.IgnoreCase) != 0
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        PropertyInfo? found = null;
        foreach (PropertyInfo property in GetProperties(type, bindingAttr))
        {
            if (!string.Equals(property.Name, name, comparison))
            {
                continue;
            }
            if (found is not null && found.DeclaringType == property.DeclaringType)
            {
                throw new AmbiguousMatchException();
            }
            found ??= property;
        }
        return found;
    }

    // As .NET filters a type's properties: by the accessors' visibility and staticness; a base type's private
    // properties are never found, and its static ones only with FlattenHierarchy.
    private static bool Matches(RuntimePropertyInfo property, BindingFlags bindingAttr, bool declared)
    {
        var accessor = property.Getter ?? property.Setter;
        if (accessor is null)
        {
            return false;
        }
        bool isPublic = property.Getter?.IsPublic == true || property.Setter?.IsPublic == true;
        if ((bindingAttr & (isPublic ? BindingFlags.Public : BindingFlags.NonPublic)) == 0 ||
            (bindingAttr & (accessor.IsStatic ? BindingFlags.Static : BindingFlags.Instance)) == 0)
        {
            return false;
        }
        if (declared)
        {
            return true;
        }
        return (isPublic || !IsPrivate(property)) &&
            (!accessor.IsStatic || (bindingAttr & BindingFlags.FlattenHierarchy) != 0);
    }

    // A property is private when every accessor it has is.
    private static bool IsPrivate(RuntimePropertyInfo property) =>
        property.Getter?.IsPrivateMember != false && property.Setter?.IsPrivateMember != false;
}
