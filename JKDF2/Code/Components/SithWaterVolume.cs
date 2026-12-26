using System;

namespace SithEngine;

/// <summary>
/// One JKDF2 underwater sector (sector flag 0x2). Sectors are convex, so the volume is stored as the
/// sector's inward-facing boundary planes; a "water"-tagged hull trigger on the same object covers physics queries.
/// </summary>
[Title( "Sith Water Volume" )]
[Category( "Sith Engine" )]
[Icon( "water" )]
[Library( "sith_water_volume" )]
public sealed class SithWaterVolume : Component
{
	/// <summary>Index of the source sector in the .JKL.</summary>
	[Property] public int SectorIndex { get; set; }

	/// <summary>Sector TINT from the .JKL, applied to the view of a camera inside this sector.</summary>
	[Property] public Vector3 Tint { get; set; } = new( 0.4f, 0.8f, 1.0f );

	[Property] public Vector3 BoundsMins { get; set; }
	[Property] public Vector3 BoundsMaxs { get; set; }

	/// <summary>World-space inward plane normals of the sector's surfaces.</summary>
	[Property, Hide] public List<Vector3> PlaneNormals { get; set; } = [];

	/// <summary>Plane distances matching <see cref="PlaneNormals"/> (normal · point on plane).</summary>
	[Property, Hide] public List<float> PlaneDistances { get; set; } = [];

	/// <summary>Whether a world position is inside this sector.</summary>
	public bool Contains( Vector3 p, float tolerance = 0.05f )
	{
		if ( p.x < BoundsMins.x - tolerance || p.y < BoundsMins.y - tolerance || p.z < BoundsMins.z - tolerance ||
			p.x > BoundsMaxs.x + tolerance || p.y > BoundsMaxs.y + tolerance || p.z > BoundsMaxs.z + tolerance )
			return false;

		int count = Math.Min( PlaneNormals.Count, PlaneDistances.Count );
		if ( count < 4 )
			return false;

		for ( int i = 0; i < count; i++ )
		{
			if ( Vector3.Dot( PlaneNormals[i], p ) - PlaneDistances[i] < -tolerance )
				return false;
		}

		return true;
	}

	/// <summary>The water sector containing a position, or null when the position is dry.</summary>
	public static SithWaterVolume Find( Scene scene, Vector3 p )
	{
		if ( scene is null )
			return null;

		foreach ( var vol in scene.GetAll<SithWaterVolume>() )
		{
			if ( vol.Contains( p ) )
				return vol;
		}

		return null;
	}

	public static bool IsUnderwater( Scene scene, Vector3 p ) => Find( scene, p ) is not null;

	/// <summary>
	/// Finds where a straight move crosses between air and water, as JKDF2 does when a thing moves
	/// through a water adjoin. Moves that stay wet or stay dry report no crossing.
	/// </summary>
	public static bool TryFindCrossing( Scene scene, Vector3 from, Vector3 to, out Vector3 point, out bool entering )
	{
		point = to;
		bool wetFrom = IsUnderwater( scene, from );
		bool wetTo = IsUnderwater( scene, to );
		entering = wetTo;
		if ( wetFrom == wetTo )
			return false;

		Vector3 a = from, b = to;
		for ( int i = 0; i < 10; i++ )
		{
			var mid = (a + b) * 0.5f;
			if ( IsUnderwater( scene, mid ) == wetFrom )
				a = mid;
			else
				b = mid;
		}

		point = (a + b) * 0.5f;
		return true;
	}

	/// <summary>
	/// kyle.cog splash handler: actors and players get +watersplash2 (splooshx.spr) on entering and leaving
	/// water, everything else gets +watersplash (splash.spr) on entering only, and not while the viewer is submerged.
	/// Both are 0.5 s animated explosion sprites.
	/// </summary>
	public static void SpawnSplash( Scene scene, Vector3 position, bool actor )
	{
		if ( Application.IsDedicatedServer || scene is null || Sandbox.Mounting.Directory.Get( "jkdf2" ) is not SithMount mount )
			return;

		if ( !actor && SithUnderwaterView.CameraUnderwater )
			return;

		SithSpriteEffect.Spawn( scene, mount, actor ? "splooshx.spr" : "splash.spr", position, Vector3.Zero, 0.5f );
	}

	/// <summary>
	/// kyle.cog make_bubbles: one to three bubbles (bubble / bubble2 / bubble3) around a point 0.075 JKU above
	/// the swimmer, rising at 0.3 / 0.45 / 0.6 JKU/s for up to 3 s and popping when they leave the water.
	/// </summary>
	public static void SpawnBubbles( Scene scene, Vector3 origin )
	{
		if ( Application.IsDedicatedServer || scene is null || Sandbox.Mounting.Directory.Get( "jkdf2" ) is not SithMount mount )
			return;

		float scale = mount.UnitScale;
		int count = Game.Random.Int( 1, 3 );
		for ( int i = 0; i < count; i++ )
		{
			int kind = Game.Random.Int( 0, 2 );
			var pos = origin + Vector3.Up * (0.075f * scale) + Vector3.Random.Normal * (0.05f * scale);
			var fx = SithSpriteEffect.Spawn( scene, mount, kind switch { 0 => "bubble.spr", 1 => "bubble2.spr", _ => "bubble3.spr" }, pos, Vector3.Zero, 3f );
			if ( fx is null )
				continue;

			fx.PlayOnce = false;
			fx.CameraPullOffset = 0f;
			fx.Velocity = Vector3.Up * ((kind switch { 0 => 0.3f, 1 => 0.45f, _ => 0.6f }) * scale);
			fx.DestroyOutsideWater = true;
		}
	}

	/// <summary>
	/// How far below the water surface a submerged position is, searching straight up to <paramref name="maxDepth"/>.
	/// Returns false when the position is dry or the water continues past the search range (or meets a ceiling).
	/// </summary>
	public static bool TryGetDepthBelowSurface( Scene scene, Vector3 p, float maxDepth, out float depth )
	{
		depth = 0f;
		if ( !IsUnderwater( scene, p ) )
			return false;

		const float Step = 8f;
		float lo = 0f;
		float hi = -1f;
		for ( float d = Step; d <= maxDepth + Step; d += Step )
		{
			if ( !IsUnderwater( scene, p + Vector3.Up * d ) )
			{
				hi = d;
				break;
			}
			lo = d;
		}

		if ( hi < 0f )
			return false;

		for ( int i = 0; i < 8; i++ )
		{
			float mid = (lo + hi) * 0.5f;
			if ( IsUnderwater( scene, p + Vector3.Up * mid ) )
				lo = mid;
			else
				hi = mid;
		}

		depth = (lo + hi) * 0.5f;
		return true;
	}
}
