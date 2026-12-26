using System;

namespace Source1.Vtmb;

/// <summary>
/// Reflection probes where the map's <c>env_cubemap</c>s stood (lump 42), the way the engine upgrades Hammer's: each one
/// renders the scene once when it's enabled, in HDR with roughness mips, rather than shipping a baked texture. Each is
/// box-projected onto the room around it, traced out to the walls, so reflections line up with the geometry and blend
/// into their neighbours. Models' <c>env_cubemap</c> reflections sample these. World surfaces keep their own patched
/// BSP cubemaps, since <c>vtmb_world</c> samples only those.
/// </summary>
internal sealed partial class MapLoader
{
	/// <summary>How far each probe's box reaches across the floor and up and down, at most.</summary>
	private const float CubemapReachHorizontal = 1024;
	private const float CubemapReachVertical = 512;

	private void BuildCubemapProbes( BspFile bsp, GameObject root )
	{
		if ( Application.IsDedicatedServer || bsp.CubemapSamples.Length == 0 )
			return;

		var lighting = new BspLightingContext();
		var probes = new GameObject( false, "cubemap probes" ) { Parent = root, IsStatic = true };
		int count = 0;
		foreach ( var sample in bsp.CubemapSamples )
		{
			if ( bsp.IsSkyboxPosition( sample.Origin ) )
				continue;

			var mins = new Vector3( -Reach( -Vector3.Forward, CubemapReachHorizontal ), -Reach( -Vector3.Left, CubemapReachHorizontal ), -Reach( Vector3.Down, CubemapReachVertical ) );
			var maxs = new Vector3( Reach( Vector3.Forward, CubemapReachHorizontal ), Reach( Vector3.Left, CubemapReachHorizontal ), Reach( Vector3.Up, CubemapReachVertical ) );
			var bounds = new BBox( mins, maxs );

			var go = new GameObject( false, $"cubemap {count++}" ) { Parent = probes, IsStatic = true, LocalPosition = sample.Origin };
			var probe = go.AddComponent<EnvmapProbe>();
			probe.Mode = EnvmapProbe.EnvmapProbeMode.Realtime;
			probe.UpdateStrategy = EnvmapProbe.CubemapDynamicUpdate.OnEnabled;
			probe.Resolution = EnvmapProbe.CubemapResolution.Small;
			probe.Projection = SceneCubemap.ProjectionMode.Box;
			probe.Bounds = bounds;
			probe.Feathering = 16;
			// A smaller room wins where boxes overlap.
			probe.Priority = -(int)Math.Ceiling( Math.Log2( Math.Max( 1, bounds.Size.x * bounds.Size.y * bounds.Size.z ) ) );
			// Characters move; a capture taken at load would keep them in the reflection forever.
			probe.RenderExcludeTags.Add( "npc" );
			probe.RenderExcludeTags.Add( "player" );
			go.Enabled = true;

			float Reach( Vector3 direction, float limit )
			{
				var hit = bsp.TraceOpaque( sample.Origin, direction * limit, lighting );
				return Math.Max( 16, hit.Fraction * limit - 1 );
			}
		}
		probes.Enabled = true;
	}
}
