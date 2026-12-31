using System;
using static Source1.BspWorldLightType;

namespace Source1;

internal sealed class MapLightingBuilder( BspFile bsp, MapLoader loader )
{
	internal sealed record PreparedProbes( int[] LightIds, List<PreparedLeaf> Leaves );
	internal readonly record struct PreparedLeaf( int LeafIndex, BBox Bounds, Vector3Int Counts, BspProbeTextureData Textures );

	internal static float IndexedLightScale( PropWorldLight light )
	{
		float scale = light.Type switch
		{
			SkyLight => 1,
			BspWorldLightType.Surface => 10000,
			_ => light.Constant + light.Linear * 100 + light.Quadratic * 10000
		};
		if ( !float.IsFinite( scale ) || scale <= 0 )
			throw new InvalidDataException( "BSP world light has invalid attenuation at the 100-unit reference distance." );
		return light.Type == SkyLight ? scale : Math.Max( scale, Math.Max( light.Intensity.x, Math.Max( light.Intensity.y, light.Intensity.z ) ) );
	}

	internal async Task<PreparedProbes> PrepareMainLightProbesAsync()
	{
		if ( bsp.ambientLighting is null ) return null;
		await GameTask.WorkerThread();
		return PrepareLightProbes( skybox: false, new BspLightingContext() );
	}

	internal PreparedProbes PrepareLightProbes( bool skybox, BspLightingContext lighting )
	{
		if ( bsp.ambientLighting is null ) return null;
		var lightIds = SelectIndexedWorldLights( skybox );
		var worldIndices = new int[bsp.worldLights.Length];
		Array.Fill( worldIndices, -1 );
		for ( int index = 0; index < lightIds.Length; index++ )
			worldIndices[lightIds[index]] = index;
		var prepared = new List<PreparedLeaf>();
		Span<Vector3> cube = stackalloc Vector3[6];
		Span<int> indices = stackalloc int[4];
		Span<float> strengths = stackalloc float[4];
		Span<float> scales = stackalloc float[4];
		for ( int leafIndex = 0; leafIndex < bsp.leaves.Length; leafIndex++ )
		{
			var leaf = bsp.leaves[leafIndex];
			if ( (leaf.Contents & 1) != 0 || (skybox ? !bsp.IsActiveSkyboxLeaf( leaf ) : bsp.skyboxAreas.Contains( leaf.Area )) )
				continue;
			var bounds = leaf.Bounds;
			if ( bounds.Size.x <= 0 || bounds.Size.y <= 0 || bounds.Size.z <= 0 )
				continue;
			var candidates = bsp.ProbeLightCandidates( leaf, lighting );
			var selected = bsp.SelectProbeLights( leafIndex, candidates, worldIndices, lighting );
			indices.Fill( -1 );
			for ( int channel = 0; channel < selected.Length; channel++ )
			{
				indices[channel] = worldIndices[selected[channel]];
				scales[channel] = IndexedLightScale( bsp.worldLights[selected[channel]] );
			}

			var counts = bsp.ProbeCounts( leafIndex, candidates.Length > 0 );
			var textures = new BspProbeTextureData( counts );
			for ( int z = 0; z < counts.z; z++ )
				for ( int y = 0; y < counts.y; y++ )
					for ( int x = 0; x < counts.x; x++ )
					{
						var position = bounds.Mins + bounds.Size * new Vector3( (x + 0.5f) / counts.x, (y + 0.5f) / counts.y, (z + 0.5f) / counts.z );
						bsp.ambientLighting.Evaluate( leafIndex, position, cube );
						strengths.Clear();
						foreach ( int index in candidates )
						{
							var light = bsp.worldLights[index];
							float strength = bsp.ProbeLightStrength( light, position, lighting );
							if ( strength <= 0 )
								continue;
							int channel = Array.IndexOf( selected, index );
							if ( channel >= 0 )
								strengths[channel] = strength * scales[channel];
							else
							{
								var direction = light.Type == SkyLight ? -light.Normal : (light.Origin - position).Normal;
								var color = light.Intensity * strength;
								for ( int side = 0; side < 6; side++ )
									cube[side] += color * Math.Max( 0, Vector3.Dot( direction, PropLightingState.Axes[side] ) );
							}
						}

						textures.Write( x + counts.x * (y + counts.y * z), cube, indices, strengths );
					}

			prepared.Add( new PreparedLeaf( leafIndex, bounds, counts, textures ) );
		}
		return new PreparedProbes( lightIds, prepared );
	}

	internal void BuildLightProbes( GameObject world, bool skybox, BspProbeTextures probeTextures, PreparedProbes prepared )
	{
		if ( prepared is null )
		{
			Log.Trace( $"{loader.FullPath}: BSP has no leaf ambient lighting; native light probes were not created." );
			return;
		}

		var root = new GameObject( false, "Source BSP lighting" )
		{
			Parent = world
		};
		world.GetComponent<SourceIrradiance>()?.Build( bsp, prepared );
		CreateIndexedWorldLights( root, skybox, prepared.LightIds );
		int clampedValues = 0;
		foreach ( var (leafIndex, bounds, counts, textures) in prepared.Leaves )
		{
			var go = new GameObject( false, $"leaf light probes {leafIndex}" )
			{
				Parent = root,
				LocalPosition = bounds.Center
			};
			var component = go.AddComponent<LightProbeVolume>();
			component.Bounds = new BBox( bounds.Mins - bounds.Center, bounds.Maxs - bounds.Center );
			component.Priority = -(int)Math.Ceiling( Math.Log2( Math.Max( 1, bounds.Size.LengthSquared ) ) );
			clampedValues += textures.ClampedValues;

			probeTextures.Add( component, counts, textures );
			go.Enabled = true;
		}

		if ( clampedValues > 0 )
			Log.Trace( $"{loader.FullPath}: {clampedValues} BSP probe lighting values were outside the half-float texture range and were clamped." );

		probeTextures.Finish();
		root.Enabled = true;
	}

	private int[] SelectIndexedWorldLights( bool skybox )
	{
		int sun = bsp.ImportedSunIndex;
		var eligible = Enumerable.Range( 0, bsp.worldLights.Length )
			.Where( index => CanIndexWorldLight( index, sun, skybox ) )
			.OrderByDescending( index => bsp.worldLights[index].Type == SkyLight ? float.MaxValue : bsp.worldLights[index].Intensity.Length )
			.ThenBy( index => index )
			.ToArray();
		int indexedLightCount = eligible.Length;
		if ( indexedLightCount > 255 )
			Log.Trace( $"BSP has {indexedLightCount} world lights; lights beyond the native 255-index limit are folded into ambient cubes." );
		return indexedLightCount > 255 ? eligible[..255] : eligible;
	}

	private void CreateIndexedWorldLights( GameObject root, bool skybox, int[] lightIds )
	{
		bool sunShadows = bsp.SunShadowsEnabled( skybox );
		for ( int bake = 0; bake < lightIds.Length; bake++ )
		{
			int index = lightIds[bake];
			var light = bsp.worldLights[index];
			float scale = IndexedLightScale( light );
			var go = new GameObject( false, $"baked world light {index}" )
			{
				Parent = root,
				LocalPosition = light.Origin
			};
			go.LocalRotation = light.Type == SkyLight ? Rotation.LookAt( light.Normal ) : Rotation.Identity;
			Light component;
			if ( light.Type == SkyLight )
			{
				var directional = go.AddComponent<DirectionalLight>();
				directional.ContactShadows = true;
				directional.IncludeStaticShadowCasters = true;
				if ( !sunShadows )
					directional.ShadowCascadeCount = 0;
				component = directional;
			}
			else
			{
				var point = go.AddComponent<PointLight>();
				point.Radius = light.Radius;
				point.ConstantAttenuation = light.Type == BspWorldLightType.Surface ? 0 : light.Constant / scale;
				point.LinearAttenuation = light.Type == BspWorldLightType.Surface ? 0 : light.Linear / scale;
				point.Attenuation = (light.Type == BspWorldLightType.Surface ? 1 : light.Quadratic) * 10000f / scale;
				component = point;
			}

			component.BakeLightIndex = bake;
			component.MixedShadows = light.Type == SkyLight;
			float intensityScale = (light.Type == SkyLight ? bsp.lightingStyles[light.Style] : 1) / scale;
			component.LightColor = new Color( light.Intensity.x * intensityScale, light.Intensity.y * intensityScale, light.Intensity.z * intensityScale );
			component.Shadows = light.Type == SkyLight;
			component.FogMode = Light.FogInfluence.Disabled;
			go.Enabled = true;
		}
	}

	private bool CanIndexWorldLight( int index, int sun, bool skybox )
	{
		var light = bsp.worldLights[index];
		if ( !bsp.UsesImportedLightstyle( light ) || (light.Flags & BspWorldLightFlags.InAmbientCube) != 0
			|| light.Type is < BspWorldLightType.Surface or > SkyLight )
			return false;
		if ( light.Type == SkyLight )
			return index == sun;
		return skybox ? bsp.IsActiveSkyboxPosition( light.Origin ) : !bsp.IsSkyboxPosition( light.Origin );
	}

	public SourceMaterialOverrides CreateBakedShadowBindings( bool skybox )
	{
		bool enabled = bsp.SunShadowsEnabled( skybox ) && bsp.worldLights.Any( light => light.Type == SkyLight && bsp.UsesImportedLightstyle( light ) && (light.Flags & BspWorldLightFlags.InAmbientCube) == 0 );

		var bindings = new SourceMaterialOverrides { MapSurface = true };
		bindings.Flags["g_flSourceBakedSunShadows"] = enabled;
		// shadow_control colors Source projected entity shadows. Applying it to the whole
		// baked irradiance in a sun cascade can extinguish unrelated indoor lighting.
		return bindings;
	}
}
