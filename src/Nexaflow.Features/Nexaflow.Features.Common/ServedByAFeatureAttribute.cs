namespace Nexaflow.Features.Common;

/// <summary>
/// Marks a contract one feature serves the others. Its one implementation, in whichever feature ships it, is built once per
/// runtime and handed to any feature's constructor that asks for the contract — null where no feature shipped one, so a feature
/// asking for it takes it as optional.
/// </summary>
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class ServedByAFeatureAttribute : Attribute;
