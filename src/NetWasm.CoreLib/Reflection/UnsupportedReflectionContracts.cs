// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Runtime.CompilerServices;

namespace System.Reflection;

[Serializable]
[System.Runtime.CompilerServices.TypeForwardedFrom("mscorlib, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089")]
public sealed class AmbiguousMatchException : SystemException
{
    public AmbiguousMatchException() { }

    public AmbiguousMatchException(string? message) : base(message) { }

    public AmbiguousMatchException(string? message, Exception? innerException) :
        base(message, innerException)
    { }
}

public interface ICustomAttributeProvider
{
    object[] GetCustomAttributes(bool inherit);

    object[] GetCustomAttributes(Type attributeType, bool inherit);

    bool IsDefined(Type attributeType, bool inherit);
}

public abstract class MemberInfo : ICustomAttributeProvider
{
    public virtual bool IsCollectible => true;
    public virtual MemberTypes MemberType => throw Unsupported();

    public virtual System.Collections.Generic.IEnumerable<CustomAttributeData> CustomAttributes =>
        GetCustomAttributesData();

    // The kept members' attributes are deployed as constructed Attributes (RuntimeTypeMembers); a member whose
    // metadata was not kept reports none, as a trimmed application does, rather than failing the query.
    public virtual System.Collections.Generic.IList<CustomAttributeData> GetCustomAttributesData() =>
        RuntimeTypeMembers.AttributeData(this);

    public override bool Equals(object? value) => base.Equals(value);

    public override int GetHashCode() => base.GetHashCode();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool operator ==(MemberInfo? left, MemberInfo? right)
    {
        if (right is null)
        {
            return left is null;
        }
        return object.ReferenceEquals(left, right) ||
            left is not null && left.Equals(right);
    }

    public static bool operator !=(MemberInfo? left, MemberInfo? right) => !(left == right);

    public virtual string Name => throw Unsupported();

    public virtual Type? DeclaringType => throw Unsupported();

    public virtual Type? ReflectedType => throw Unsupported();

    public virtual Module Module => throw Unsupported();

    public virtual int MetadataToken => throw Unsupported();

    public virtual bool HasSameMetadataDefinitionAs(MemberInfo other) => throw Unsupported();

    public virtual object[] GetCustomAttributes(bool inherit) =>
        throw Unsupported();

    public virtual object[] GetCustomAttributes(Type attributeType, bool inherit) =>
        throw Unsupported();

    public virtual bool IsDefined(Type attributeType, bool inherit) =>
        throw Unsupported();

    private static PlatformNotSupportedException Unsupported() => new(
        "Runtime member metadata is unavailable because reflection metadata is not deployed.");
}

public abstract partial class MethodBase : MemberInfo
{
    public virtual bool IsStatic => (Attributes & MethodAttributes.Static) != 0;

    public virtual bool IsPublic => (Attributes & MethodAttributes.MemberAccessMask) == MethodAttributes.Public;

    public virtual ParameterInfo[] GetParameters() => throw UnsupportedMetadata();

    // Whether the compiler planned the member for the expression interpreter's member execution.
    internal virtual bool IsExpressionExecutable => false;

    // The compiler lowers every call, these included, to the handle's method; the bodies are
    // what a delegate or function pointer to them runs.
    public static MethodBase GetMethodFromHandle(RuntimeMethodHandle handle) => GetMethodFromHandle(handle);

    public static MethodBase GetMethodFromHandle(
        RuntimeMethodHandle handle,
        RuntimeTypeHandle declaringType) => GetMethodFromHandle(handle, declaringType);

    private static PlatformNotSupportedException UnsupportedMetadata() => new(
        "Runtime method metadata is unavailable because its compiler descriptor was not deployed.");

    internal static unsafe ParameterInfo[] CreateParameters(MethodBase member, nint typeIds, int count)
    {
        var parameters = new ParameterInfo[count];
        var ids = (int*)typeIds;
        // A kept method's parameter metadata (RuntimeTypeMembers), when the program reads it.
        var records = count == 0 ? null : RuntimeTypeMembers.DeclaredParameters(member);
        for (var index = 0; index < count; index++)
        {
            parameters[index] = new RuntimeParameterInfo(ids[index], member, index,
                records is not null && index < records.Length ? records[index] : null);
        }
        return parameters;
    }
}

public abstract partial class MethodInfo : MethodBase
{
    // Equality declarations retained from upstream MethodInfo for standard DLL binding.
    public override bool Equals(object? obj) => base.Equals(obj);
    public override int GetHashCode() => base.GetHashCode();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool operator ==(MethodInfo? left, MethodInfo? right)
    {
        // Test "right" first to allow branch elimination when inlined for null checks (== null)
        // so it can become a simple test
        if (right is null)
        {
            return left is null;
        }

        // Try fast reference equality and opposite null check prior to calling the slower virtual Equals
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        return left is not null && left.Equals(right);
    }

    public static bool operator !=(MethodInfo? left, MethodInfo? right) => !(left == right);

    public virtual Type ReturnType => throw UnsupportedMetadata();

    public override bool IsGenericMethod => false;

    public override bool IsGenericMethodDefinition => false;

    public override bool ContainsGenericParameters => false;

    internal virtual PropertyInfo? AssociatedProperty => null;

    private static PlatformNotSupportedException UnsupportedMetadata() => new(
        "Runtime method metadata is unavailable because its compiler descriptor was not deployed.");
}

public abstract partial class ConstructorInfo : MethodBase;

public abstract partial class FieldInfo : MemberInfo
{
    public virtual Type FieldType => throw UnsupportedMetadata();

    public virtual bool IsStatic => (Attributes & FieldAttributes.Static) != 0;

    public virtual bool IsInitOnly => (Attributes & FieldAttributes.InitOnly) != 0;

    public virtual bool IsLiteral => (Attributes & FieldAttributes.Literal) != 0;

    // Lowered like MethodBase.GetMethodFromHandle.
    public static FieldInfo GetFieldFromHandle(RuntimeFieldHandle handle) => GetFieldFromHandle(handle);

    public static FieldInfo GetFieldFromHandle(
        RuntimeFieldHandle handle,
        RuntimeTypeHandle declaringType) => GetFieldFromHandle(handle, declaringType);

    private static PlatformNotSupportedException UnsupportedMetadata() => new(
        "Runtime field metadata is unavailable because its compiler descriptor was not deployed.");
}

public abstract partial class PropertyInfo : MemberInfo
{
    public virtual Type PropertyType => throw UnsupportedMetadata();

    public virtual bool CanRead => GetGetMethod(nonPublic: true) is not null;

    public virtual bool CanWrite => GetSetMethod(nonPublic: true) is not null;

    public virtual MethodInfo? GetGetMethod(bool nonPublic) =>
        throw UnsupportedMetadata();

    public virtual MethodInfo? GetSetMethod(bool nonPublic) =>
        throw UnsupportedMetadata();

    private static PlatformNotSupportedException UnsupportedMetadata() => new(
        "Runtime property metadata is unavailable because its compiler descriptor was not deployed.");
}

public partial class ParameterInfo
{
    protected ParameterInfo() { }
    public virtual System.Collections.Generic.IEnumerable<CustomAttributeData> CustomAttributes =>
        GetCustomAttributesData();

    public virtual System.Collections.Generic.IList<CustomAttributeData> GetCustomAttributesData() =>
        Array.Empty<CustomAttributeData>();

    public virtual Type ParameterType => ClassImpl!;
}

internal static class RuntimeMemberFlags
{
    internal const int Static = 1 << 0;
    internal const int Public = 1 << 1;
    internal const int InitOnly = 1 << 2;
    internal const int Literal = 1 << 3;
    internal const int GenericMethod = 1 << 4;
    internal const int GenericMethodDefinition = 1 << 5;
    internal const int ContainsGenericParameters = 1 << 6;
    internal const int ExpressionExecutable = 1 << 7;
    internal const int Private = 1 << 8;
}

internal sealed class RuntimeMethodInfo : MethodInfo
{
    public override CallingConventions CallingConvention => throw new PlatformNotSupportedException(
        "Runtime method calling-convention metadata is not recorded by this NetWasm descriptor.");

    internal int DeclaringTypeId;
    internal int RequiresDeclaringType;
    internal int Flags;
    internal int ReturnTypeId;
    internal nint ParameterTypeIds;
    internal int ParameterCount;
    internal string? MetadataName;
    internal RuntimePropertyInfo? Property;

    internal RuntimeMethodInfo(int declaringTypeId, int requiresDeclaringType)
    {
        DeclaringTypeId = declaringTypeId;
        RequiresDeclaringType = requiresDeclaringType;
    }

    public override string Name => MetadataName ?? throw MissingName();

    public override Type DeclaringType => Type.GetTypeFromSemanticId(DeclaringTypeId);

    public override bool IsStatic => (Flags & RuntimeMemberFlags.Static) != 0;

    public override bool IsPublic => (Flags & RuntimeMemberFlags.Public) != 0;

    internal bool IsPrivateMember => (Flags & RuntimeMemberFlags.Private) != 0;

    public override MethodAttributes Attributes =>
        (IsStatic ? MethodAttributes.Static : 0) |
        (IsPublic ? MethodAttributes.Public : IsPrivateMember ? MethodAttributes.Private : MethodAttributes.Family) |
        (Property is not null ? MethodAttributes.SpecialName : 0);

    public override ParameterInfo[] GetParameters() =>
        CreateParameters(this, ParameterTypeIds, ParameterCount);

    public override object? Invoke(object? obj, BindingFlags invokeAttr, Binder? binder, object?[]? parameters,
        Globalization.CultureInfo? culture) => RuntimeTypeMembers.Invoke(this, obj, parameters, invokeAttr, binder);

    public override object[] GetCustomAttributes(bool inherit) => RuntimeTypeMembers.GetAttributes(this);

    public override object[] GetCustomAttributes(Type attributeType, bool inherit) =>
        RuntimeTypeMembers.Select(RuntimeTypeMembers.GetAttributes(this), attributeType);

    public override bool IsDefined(Type attributeType, bool inherit) =>
        RuntimeTypeMembers.Select(RuntimeTypeMembers.GetAttributes(this), attributeType).Length != 0;

    public override MethodInfo GetBaseDefinition() => this;

    public override Type ReturnType => Type.GetTypeFromSemanticId(ReturnTypeId);

    public override bool IsGenericMethod =>
        (Flags & RuntimeMemberFlags.GenericMethod) != 0;

    public override bool IsGenericMethodDefinition =>
        (Flags & RuntimeMemberFlags.GenericMethodDefinition) != 0;

    public override bool ContainsGenericParameters =>
        (Flags & RuntimeMemberFlags.ContainsGenericParameters) != 0;

    internal override PropertyInfo? AssociatedProperty => Property;

    internal override bool IsExpressionExecutable =>
        (Flags & RuntimeMemberFlags.ExpressionExecutable) != 0;

    private static InvalidOperationException MissingName() => new(
        "The compiler-generated member descriptor is missing its demanded name.");
}

internal sealed class RuntimeConstructorInfo : ConstructorInfo
{
    internal int DeclaringTypeId;
    internal int RequiresDeclaringType;
    internal int Flags;
    internal nint ParameterTypeIds;
    internal int ParameterCount;
    internal string? MetadataName;

    internal RuntimeConstructorInfo(int declaringTypeId, int requiresDeclaringType)
    {
        DeclaringTypeId = declaringTypeId;
        RequiresDeclaringType = requiresDeclaringType;
    }

    public override string Name => MetadataName ?? throw MissingName();

    public override Type DeclaringType => Type.GetTypeFromSemanticId(DeclaringTypeId);

    public override bool IsStatic => (Flags & RuntimeMemberFlags.Static) != 0;

    public override bool IsPublic => (Flags & RuntimeMemberFlags.Public) != 0;

    internal bool IsPrivateMember => (Flags & RuntimeMemberFlags.Private) != 0;

    public override MethodAttributes Attributes =>
        (IsStatic ? MethodAttributes.Static : 0) |
        (IsPublic ? MethodAttributes.Public : IsPrivateMember ? MethodAttributes.Private : MethodAttributes.Family) |
        MethodAttributes.SpecialName | MethodAttributes.RTSpecialName;

    public override ParameterInfo[] GetParameters() =>
        CreateParameters(this, ParameterTypeIds, ParameterCount);

    public override object Invoke(BindingFlags invokeAttr, Binder? binder, object?[]? parameters,
        Globalization.CultureInfo? culture) => RuntimeTypeMembers.Invoke(this, null, parameters, invokeAttr, binder)!;

    public override object? Invoke(object? obj, BindingFlags invokeAttr, Binder? binder, object?[]? parameters,
        Globalization.CultureInfo? culture) => obj is null
            ? RuntimeTypeMembers.Invoke(this, null, parameters, invokeAttr, binder)
            : throw new PlatformNotSupportedException("Running a constructor on an existing object is unavailable on NetWasm.");

    public override object[] GetCustomAttributes(bool inherit) => RuntimeTypeMembers.GetAttributes(this);

    public override object[] GetCustomAttributes(Type attributeType, bool inherit) =>
        RuntimeTypeMembers.Select(RuntimeTypeMembers.GetAttributes(this), attributeType);

    public override bool IsDefined(Type attributeType, bool inherit) =>
        RuntimeTypeMembers.Select(RuntimeTypeMembers.GetAttributes(this), attributeType).Length != 0;

    internal override bool IsExpressionExecutable =>
        (Flags & RuntimeMemberFlags.ExpressionExecutable) != 0;

    private static InvalidOperationException MissingName() => new(
        "The compiler-generated member descriptor is missing its demanded name.");
}

internal sealed class RuntimeFieldInfo : FieldInfo
{
    internal int DeclaringTypeId;
    internal int RequiresDeclaringType;
    internal int Flags;
    internal int FieldTypeId;
    internal string? MetadataName;

    internal RuntimeFieldInfo(int declaringTypeId, int requiresDeclaringType)
    {
        DeclaringTypeId = declaringTypeId;
        RequiresDeclaringType = requiresDeclaringType;
    }

    public override string Name => MetadataName ?? throw MissingName();

    public override Type DeclaringType => Type.GetTypeFromSemanticId(DeclaringTypeId);

    public override Type FieldType => Type.GetTypeFromSemanticId(FieldTypeId);

    public override bool IsStatic => (Flags & RuntimeMemberFlags.Static) != 0;

    public override bool IsInitOnly => (Flags & RuntimeMemberFlags.InitOnly) != 0;

    public override bool IsLiteral => (Flags & RuntimeMemberFlags.Literal) != 0;

    private static InvalidOperationException MissingName() => new(
        "The compiler-generated member descriptor is missing its demanded name.");
}

internal sealed class RuntimePropertyInfo : PropertyInfo
{
    public override Type[] GetOptionalCustomModifiers() => throw MissingModifiers();
    public override Type[] GetRequiredCustomModifiers() => throw MissingModifiers();
    private static PlatformNotSupportedException MissingModifiers() => new(
        "Runtime property custom-modifier metadata is not recorded by this NetWasm descriptor.");

    internal int DeclaringTypeId;
    internal int PropertyTypeId;
    internal string? MetadataName;
    internal RuntimeMethodInfo? Getter;
    internal RuntimeMethodInfo? Setter;

    internal RuntimePropertyInfo(int declaringTypeId, int propertyTypeId)
    {
        DeclaringTypeId = declaringTypeId;
        PropertyTypeId = propertyTypeId;
    }

    public override string Name => MetadataName ?? throw MissingName();

    public override Type DeclaringType => Type.GetTypeFromSemanticId(DeclaringTypeId);

    public override Type PropertyType => Type.GetTypeFromSemanticId(PropertyTypeId);

    public override MethodInfo? GetGetMethod(bool nonPublic) =>
        nonPublic || Getter?.IsPublic is true ? Getter : null;

    public override PropertyAttributes Attributes => PropertyAttributes.None;

    // The property's own attributes (RuntimeTypeMembers); a property inherits none from one it overrides here.
    public override object[] GetCustomAttributes(bool inherit) => RuntimeTypeMembers.GetAttributes(this);

    public override object[] GetCustomAttributes(Type attributeType, bool inherit) =>
        RuntimeTypeMembers.Select(RuntimeTypeMembers.GetAttributes(this), attributeType);

    public override bool IsDefined(Type attributeType, bool inherit) =>
        RuntimeTypeMembers.Select(RuntimeTypeMembers.GetAttributes(this), attributeType).Length != 0;

    public override MethodInfo[] GetAccessors(bool nonPublic)
    {
        var accessors = new System.Collections.Generic.List<MethodInfo>(2);
        if (GetGetMethod(nonPublic) is { } getter) accessors.Add(getter);
        if (GetSetMethod(nonPublic) is { } setter) accessors.Add(setter);
        return accessors.ToArray();
    }

    // The index parameters are the getter's parameters, or the setter's but its value.
    public override ParameterInfo[] GetIndexParameters()
    {
        if (Getter is { } getter)
        {
            return getter.GetParameters();
        }
        var parameters = Setter?.GetParameters() ?? [];
        return parameters.Length == 0 ? parameters : parameters[..^1];
    }

    public override MethodInfo? GetSetMethod(bool nonPublic) =>
        nonPublic || Setter?.IsPublic is true ? Setter : null;

    public override void SetValue(object? obj, object? value, BindingFlags invokeAttr,
        Binder? binder, object?[]? index, Globalization.CultureInfo? culture)
    {
        if (binder is not null || (invokeAttr & ~BindingFlags.DoNotWrapExceptions) != 0)
        {
            throw new PlatformNotSupportedException("Custom binding is unavailable for NetWasm runtime property setters.");
        }

        RuntimeMethodInfo setter = Setter ?? throw new ArgumentException("Property set method not found.");
        int indexCount = index?.Length ?? 0;
        if (setter.ParameterCount != indexCount + 1)
        {
            throw new TargetParameterCountException();
        }
        if (!setter.IsExpressionExecutable || indexCount != 0)
        {
            throw new PlatformNotSupportedException("The property setter is outside the executable NetWasm profile.");
        }
        if (!setter.IsStatic && !DeclaringType.IsInstanceOfType(obj))
        {
            throw new TargetException("Object does not match target type.");
        }

        Type propertyType = PropertyType;
        if (value is null ? propertyType.IsValueType : !propertyType.IsInstanceOfType(value))
        {
            throw new ArgumentException("Object of the supplied type cannot be assigned to this property.", nameof(value));
        }

        try
        {
            RuntimeMemberExecution.InvokeMethod(setter, obj, [value]);
        }
        catch (Exception exception) when ((invokeAttr & BindingFlags.DoNotWrapExceptions) == 0)
        {
            throw new TargetInvocationException(exception);
        }
    }

    private static InvalidOperationException MissingName() => new(
        "The compiler-generated member descriptor is missing its demanded name.");
}

// A parameter of a method descriptor: its type always; its name, flags and default where the program keeps the
// method's parameter metadata (RuntimeTypeMembers.DeclaredParameters), and its own attributes.
internal sealed class RuntimeParameterInfo(int parameterTypeId, MethodBase? member = null, int position = -1,
    RuntimeParameterRecord? record = null) : ParameterInfo
{
    internal int ParameterTypeId = parameterTypeId;

    public override Type ParameterType => Type.GetTypeFromSemanticId(ParameterTypeId);
    public override ParameterAttributes Attributes => (ParameterAttributes)(record ?? throw MissingMetadata()).Attributes;
    public override MemberInfo Member => member ?? throw MissingMetadata();
    public override string? Name => (record ?? throw MissingMetadata()).Name;
    public override int Position => member is not null ? position : throw MissingMetadata();
    public override bool HasDefaultValue => (record ?? throw MissingMetadata()).HasDefault;
    // As .NET reads a parameter without a default: Missing for an optional one, DBNull otherwise.
    public override object? DefaultValue => (record ?? throw MissingMetadata()) switch
    {
        { HasDefault: true } known => known.DefaultValue,
        _ when IsOptional => Missing.Value,
        _ => DBNull.Value,
    };
    public override object? RawDefaultValue => DefaultValue;
    public override int MetadataToken => throw MissingMetadata();
    public override bool IsDefined(Type attributeType, bool inherit) =>
        RuntimeTypeMembers.Select(Own(), attributeType).Length != 0;
    public override object[] GetCustomAttributes(bool inherit) => Own();
    public override object[] GetCustomAttributes(Type attributeType, bool inherit) =>
        RuntimeTypeMembers.Select(Own(), attributeType);
    public override System.Collections.Generic.IList<CustomAttributeData> GetCustomAttributesData() =>
        member is null ? Array.Empty<CustomAttributeData>() : RuntimeTypeMembers.AttributeData(Own());
    internal Attribute[] Own() => member is not null
        ? RuntimeTypeMembers.GetAttributes(member, position)
        : throw MissingMetadata();
    public override Type[] GetOptionalCustomModifiers() => throw MissingMetadata();
    public override Type[] GetRequiredCustomModifiers() => throw MissingMetadata();

    private static PlatformNotSupportedException MissingMetadata() => new(
        "Requested runtime parameter metadata is not recorded by this NetWasm descriptor.");
}
