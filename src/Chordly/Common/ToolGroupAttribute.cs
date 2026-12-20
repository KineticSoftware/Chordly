namespace Chordly.Common;

/// <summary>Names the tool group a tool class belongs to (used in docs, <c>--print-invite --groups</c> and permission sets).</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public sealed class ToolGroupAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}
