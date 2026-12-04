// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;

namespace System.Reflection;

// A kept member's constructed attribute exposed through CustomAttributeData. The compiler deploys attributes as
// constructed instances (RuntimeTypeMembers.DeclaredAttributes); this adapter lets a query that only inspects the
// attribute type see the same metadata without a separate blob. Constructor arguments and named arguments were
// consumed while constructing the instance, and are empty here.
internal sealed class RuntimeCustomAttributeData(Attribute attribute) : CustomAttributeData
{
    public override Type AttributeType => attribute.GetType();

    public override IList<CustomAttributeTypedArgument> ConstructorArguments =>
        Array.Empty<CustomAttributeTypedArgument>();

    public override IList<CustomAttributeNamedArgument> NamedArguments =>
        Array.Empty<CustomAttributeNamedArgument>();

    public override string ToString() => "[" + AttributeType.FullName + "]";
}
