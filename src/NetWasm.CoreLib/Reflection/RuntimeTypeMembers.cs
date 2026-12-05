// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: LicenseRef-NetWasm-Community-1.0

using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace System.Reflection;

// A parameter's metadata as the compiler records it for a kept method (RuntimeTypeMembers.DeclaredParameters).
internal sealed class RuntimeParameterRecord(string? name, int attributes, bool hasDefault, object? defaultValue)
{
    internal readonly string? Name = name;
    internal readonly int Attributes = attributes;
    internal readonly bool HasDefault = hasDefault;
    internal readonly object? DefaultValue = defaultValue;
}

// Run-time member reflection over the members the program keeps: the ones trimming annotations name
// ([DynamicallyAccessedMembers], [DynamicDependency]) and the ones an expression tree names. A member the program does
// not keep is not found, as on a trimmed .NET application. The compiler replaces the Declared* tables' bodies
// (RuntimeTypeMemberTableReducer) with chains of comparisons over the kept members; these bodies answer a program that
// keeps none.
internal static class RuntimeTypeMembers
{
    private const int PropertyPosition = -2;
    private const int MemberPosition = -1;

    // One accessor of each kept property the type itself declares.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static MethodBase[] DeclaredPropertyAccessors(Type type) => new MethodBase[0];

    // Each kept method and constructor the type itself declares.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static MethodBase[] DeclaredMethods(Type type) => new MethodBase[0];

    // The own custom attributes, newly constructed, of the property keyed by its accessor (its getter, or its setter
    // when it has none) at position -2, of the method itself at -1, or of its parameter at position; null when one of
    // them cannot be constructed.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static Attribute[]? DeclaredAttributes(MethodBase key, int position) => new Attribute[0];

    // The kept method's parameter metadata, by position; null when the program records none for it.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static RuntimeParameterRecord[]? DeclaredParameters(MethodBase method) => null;

    internal static Attribute[] GetAttributes(RuntimePropertyInfo property)
    {
        MethodBase accessor = (MethodBase?)property.Getter ?? property.Setter ??
            throw new InvalidOperationException("A property descriptor has no accessor.");
        return DeclaredAttributes(accessor, PropertyPosition) ?? throw Unbuildable("property", property.Name);
    }

    internal static Attribute[] GetAttributes(MethodBase method) =>
        DeclaredAttributes(method, MemberPosition) ?? throw Unbuildable("member", method.Name);

    internal static Attribute[] GetAttributes(MethodBase method, int position) =>
        DeclaredAttributes(method, position) ?? throw Unbuildable("a parameter of", method.Name);

    // The own attributes of a property, method or constructor the program keeps; null for any other member.
    internal static Attribute[]? MemberAttributes(MemberInfo element) => element switch
    {
        RuntimePropertyInfo property => GetAttributes(property),
        RuntimeMethodInfo or RuntimeConstructorInfo => GetAttributes((MethodBase)element),
        _ => null,
    };

    // The kept member's attributes as CustomAttributeData, for a query that inspects data rather than constructing
    // attributes. A member whose metadata was not kept reports none.
    internal static IList<CustomAttributeData> AttributeData(MemberInfo element)
    {
        Attribute[]? attributes = MemberAttributes(element);
        return attributes is null || attributes.Length == 0
            ? Array.Empty<CustomAttributeData>()
            : AttributeData(attributes);
    }

    internal static IList<CustomAttributeData> AttributeData(Attribute[] attributes)
    {
        var data = new CustomAttributeData[attributes.Length];
        for (int index = 0; index < attributes.Length; index++)
        {
            data[index] = new RuntimeCustomAttributeData(attributes[index]);
        }
        return data;
    }

    private static PlatformNotSupportedException Unbuildable(string kind, string name) => new(
        "An attribute of " + kind + " '" + name + "' cannot be constructed on NetWasm.");

    // The attributes the filter takes.
    internal static Attribute[] Select(Attribute[] attributes, Type attributeType)
    {
        ArgumentNullException.ThrowIfNull(attributeType);
        var selected = new List<Attribute>();
        foreach (Attribute attribute in attributes)
        {
            if (attributeType.IsInstanceOfType(attribute))
            {
                selected.Add(attribute);
            }
        }
        return selected.ToArray();
    }

    internal static T[] Select<T>(Attribute[] attributes) where T : Attribute
    {
        var selected = new List<T>();
        foreach (Attribute attribute in attributes)
        {
            if (attribute is T match)
            {
                selected.Add(match);
            }
        }
        return selected.ToArray();
    }

    internal static T? Single<T>(T[] matches) where T : Attribute => matches.Length switch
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
                var key = property.Getter ?? property.Setter;
                if (key is not null &&
                    Matches(property.Getter?.IsPublic == true || property.Setter?.IsPublic == true, key.IsStatic,
                        IsPrivate(property), bindingAttr, declared) &&
                    names.Add(property.Name))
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
        PropertyInfo? found = null;
        foreach (PropertyInfo property in GetProperties(type, bindingAttr))
        {
            if (!NameMatches(property.Name, name, bindingAttr))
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

    // The type's own kept constructors the flags take.
    internal static ConstructorInfo[] GetConstructors(Type type, BindingFlags bindingAttr)
    {
        var constructors = new List<ConstructorInfo>();
        foreach (MethodBase member in DeclaredMethods(type))
        {
            if (member is RuntimeConstructorInfo constructor &&
                Matches(constructor.IsPublic, constructor.IsStatic, constructor.IsPrivateMember, bindingAttr, declared: true))
            {
                constructors.Add(constructor);
            }
        }
        return constructors.ToArray();
    }

    internal static ConstructorInfo? GetConstructor(Type type, BindingFlags bindingAttr, Type[]? types)
    {
        ConstructorInfo? found = null;
        foreach (ConstructorInfo constructor in GetConstructors(type, bindingAttr))
        {
            if (types is not null && !ParametersMatch(constructor, types))
            {
                continue;
            }
            if (found is not null)
            {
                throw new AmbiguousMatchException();
            }
            found = constructor;
        }
        return found;
    }

    // The kept methods of the type and, unless DeclaredOnly, of its bases the flags take; a base's private methods are
    // never taken, and its static ones only with FlattenHierarchy. An override and the method it overrides are both
    // found: the descriptor does not record which methods override.
    internal static MethodInfo[] GetMethods(Type type, BindingFlags bindingAttr)
    {
        var methods = new List<MethodInfo>();
        for (Type? owner = type; owner is not null; owner = owner.BaseType)
        {
            bool declared = owner == type;
            foreach (MethodBase member in DeclaredMethods(owner))
            {
                if (member is RuntimeMethodInfo method &&
                    Matches(method.IsPublic, method.IsStatic, method.IsPrivateMember, bindingAttr, declared))
                {
                    methods.Add(method);
                }
            }
            if ((bindingAttr & BindingFlags.DeclaredOnly) != 0)
            {
                break;
            }
        }
        return methods.ToArray();
    }

    internal static MethodInfo? GetMethod(Type type, string name, BindingFlags bindingAttr, Type[]? types)
    {
        ArgumentNullException.ThrowIfNull(name);
        MethodInfo? found = null;
        foreach (MethodInfo method in GetMethods(type, bindingAttr))
        {
            if (!NameMatches(method.Name, name, bindingAttr) || types is not null && !ParametersMatch(method, types))
            {
                continue;
            }
            if (found is not null && found.DeclaringType == method.DeclaringType)
            {
                throw new AmbiguousMatchException();
            }
            found ??= method;
        }
        return found;
    }

    private static bool NameMatches(string actual, string name, BindingFlags bindingAttr) =>
        string.Equals(actual, name,
            (bindingAttr & BindingFlags.IgnoreCase) != 0 ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static bool ParametersMatch(MethodBase method, Type[] types)
    {
        var parameters = method.GetParameters();
        if (parameters.Length != types.Length)
        {
            return false;
        }
        for (int index = 0; index < types.Length; index++)
        {
            if (parameters[index].ParameterType != types[index])
            {
                return false;
            }
        }
        return true;
    }

    // As .NET filters a type's members: by visibility and staticness; a base type's private members are never found,
    // and its static ones only with FlattenHierarchy.
    private static bool Matches(bool isPublic, bool isStatic, bool isPrivate, BindingFlags bindingAttr, bool declared)
    {
        if ((bindingAttr & (isPublic ? BindingFlags.Public : BindingFlags.NonPublic)) == 0 ||
            (bindingAttr & (isStatic ? BindingFlags.Static : BindingFlags.Instance)) == 0)
        {
            return false;
        }
        return declared ||
            (isPublic || !isPrivate) && (!isStatic || (bindingAttr & BindingFlags.FlattenHierarchy) != 0);
    }

    // A property is private when every accessor it has is.
    private static bool IsPrivate(RuntimePropertyInfo property) =>
        property.Getter?.IsPrivateMember != false && property.Setter?.IsPrivateMember != false;

    // MethodBase.Invoke and ConstructorInfo.Invoke for a kept member the program executes through member invocation: a
    // null argument for a value-type parameter is its default, Type.Missing an optional parameter's default; each
    // argument must be assignable to its parameter. The member's own exception is wrapped in a
    // TargetInvocationException unless DoNotWrapExceptions asks otherwise.
    internal static object? Invoke(MethodBase method, object? target, object?[]? arguments, BindingFlags invokeAttr,
        Binder? binder)
    {
        if (binder is not null || (invokeAttr & ~(BindingFlags.DoNotWrapExceptions | BindingFlags.InvokeMethod |
                BindingFlags.CreateInstance)) != 0)
        {
            throw new PlatformNotSupportedException("Custom binding is unavailable for NetWasm reflection invocation.");
        }
        if (!method.IsExpressionExecutable)
        {
            throw new PlatformNotSupportedException(
                "The member '" + method.Name + "' is outside the program's executable reflection members on NetWasm.");
        }
        var parameters = method.GetParameters();
        int count = arguments?.Length ?? 0;
        if (count != parameters.Length)
        {
            throw new TargetParameterCountException();
        }
        bool constructor = method is ConstructorInfo;
        if (!constructor && !method.IsStatic && !method.DeclaringType!.IsInstanceOfType(target))
        {
            throw target is null
                ? new TargetException("Non-static method requires a target.")
                : new TargetException("Object does not match target type.");
        }
        object?[]? checkedArguments = count == 0 ? null : new object?[count];
        for (int index = 0; index < count; index++)
        {
            object? argument = arguments![index];
            var parameter = parameters[index];
            Type parameterType = parameter.ParameterType;
            if (ReferenceEquals(argument, Type.Missing) && parameter.HasDefaultValue)
            {
                argument = parameter.DefaultValue;
            }
            if (parameterType.IsByRef || parameterType.IsPointer)
            {
                throw new PlatformNotSupportedException(
                    "By-reference and pointer parameters are unavailable for NetWasm reflection invocation.");
            }
            if (argument is null)
            {
                if (parameterType.IsValueType && Nullable.GetUnderlyingType(parameterType) is null)
                {
                    argument = RuntimeHelpers.GetUninitializedObject(parameterType);
                }
            }
            else if (!parameterType.IsInstanceOfType(argument))
            {
                throw new ArgumentException("Object of type '" + argument.GetType() +
                    "' cannot be converted to type '" + parameterType + "'.");
            }
            checkedArguments![index] = argument;
        }
        try
        {
            return RuntimeMemberExecution.InvokeMethod(method, constructor ? null : target, checkedArguments);
        }
        catch (Exception exception) when ((invokeAttr & BindingFlags.DoNotWrapExceptions) == 0)
        {
            throw new TargetInvocationException(exception);
        }
    }
}
