using Sandbox;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record SplatSetup( string[] Marks, Vector2 Scale, float NetworkScale, float Life, float Depth )
{
	public ProjectileSplat Load( string mount ) => new(
		Marks.Select( path => GameResource.Load<DecalDefinition>( $"mount://{mount}/{path}" ) ).ToArray(), Scale, NetworkScale, Life, Depth );
}
