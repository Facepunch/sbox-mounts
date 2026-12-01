using System;
using static Source1.Vtmb.BspWorldLightType;

namespace Source1.Vtmb;

/// <summary>
/// Model lighting as Bloodlines' light cache gives it: one light probe volume per BSP leaf, so light can't cross a wall.
/// Each probe holds a retail ambient cube and the <see cref="ModelLightCount"/> strongest lights that reach it
/// unblocked. Those lights are spawned as indexed baked lights, so they only light models through the probes; weaker
/// lights fold into the cube. Ported from the SourceEngine mount's <c>MapLightingBuilder</c>.
/// Styled lights stay out of the probes and are spawned as runtime lights by <see cref="BuildLights"/>.
/// </summary>
internal sealed partial class MapLoader
{
	/// <summary><c>r_worldlights</c>: retail lights a model with its two strongest lights.</summary>
	private const int ModelLightCount = 2;

	private ModelProbeTextures _probeTextures;

	/// <summary>World lights the probes light models with. <see cref="BuildLights"/> spawns no runtime light for these.</summary>
	private readonly HashSet<int> _indexedLights = [];

	private void BuildModelLightProbes( BspFile bsp, GameObject root )
	{
		_indexedLights.Clear();
		if ( Application.IsDedicatedServer || bsp.Leaves.Length == 0 || bsp.LightingData.Length == 0 )
			return;

		var styles = BspGeometry.BuildLightstylePatterns( bsp ).Select( pattern => LightmapCodec.StyleValue( pattern, 0 ) ).ToArray();
		var lights = bsp.WorldLights;
		var sky = lights.FirstOrDefault( light => light.Type == SkyAmbient ).Intensity;
		int sun = Array.FindIndex( lights, light => light.Type == SkyLight && light.Style == 0 );
		var eligible = new bool[lights.Length];
		for ( int index = 0; index < lights.Length; index++ )
		{
			var light = lights[index];
			eligible[index] = light.Style == 0 && styles[0] > 0 && (light.Type == SkyLight
				? index == sun
				: light.Type is BspWorldLightType.Surface or Point or Spotlight && !bsp.IsSkyboxPosition( light.Origin ));
			// Every unstyled light reaches models through the probes, indexed or folded into the cube.
			if ( eligible[index] )
				_indexedLights.Add( index );
		}

		var leaves = Enumerable.Range( 0, bsp.Leaves.Length ).Where( index =>
		{
			var leaf = bsp.Leaves[index];
			var size = bsp.LeafBounds( index ).Size;
			return (leaf.Contents & BspContents.Solid) == 0 && leaf.Area != bsp.SkyboxArea && size.x > 0 && size.y > 0 && size.z > 0;
		} ).ToArray();

		// Pass 1: each leaf's probes, the light reaching each one, and the lights the leaf would index.
		var plans = new LeafPlan[leaves.Length];
		var pvsCache = new System.Collections.Concurrent.ConcurrentDictionary<int, byte[]>();
		var context = new BspLightingContext();
		for ( var i = 0; i < leaves.Length; i++ )
			plans[i] = PlanLeaf( bsp, leaves[i], styles, eligible, pvsCache, context );

		// The native index is a byte: the lights the most leaves select get one, the rest fold into the cubes.
		var selections = new Dictionary<int, int>();
		foreach ( var plan in plans )
			foreach ( var light in plan.Selected )
				selections[light] = selections.GetValueOrDefault( light ) + 1;
		var indexed = selections.Keys.OrderByDescending( index => lights[index].Type == SkyLight )
			.ThenByDescending( index => selections[index] ).ThenBy( index => index ).Take( 255 ).ToArray();
		if ( selections.Count > indexed.Length )
			Warn( $"{selections.Count} world lights are selected by model probes; {selections.Count - indexed.Length} beyond the 255 indexed-light limit fold into ambient cubes" );

		var lightingRoot = new GameObject( false, "model lighting" ) { Parent = root, IsStatic = true };
		var bakeIndices = CreateIndexedLights( bsp, lightingRoot, styles, indexed );
		lightingRoot.AddComponent<SourceModelShadows>();

		// Pass 2: the ambient cubes, with every light that didn't get a channel folded in.
		var results = new ModelProbeData[leaves.Length];
		for ( var i = 0; i < leaves.Length; i++ )
			results[i] = BakeLeaf( bsp, plans[i], styles, sky, bakeIndices );

		_probeTextures = new ModelProbeTextures( ResourcePrefix );
		var volumes = new List<GameObject>( leaves.Length );
		for ( int i = 0; i < leaves.Length; i++ )
		{
			var bounds = bsp.LeafBounds( leaves[i] );
			var go = new GameObject( false, $"leaf light probes {leaves[i]}" ) { Parent = lightingRoot, IsStatic = true, LocalPosition = bounds.Center };
			var volume = go.AddComponent<LightProbeVolume>();
			volume.Bounds = new BBox( bounds.Mins - bounds.Center, bounds.Maxs - bounds.Center );
			// A smaller leaf wins where volumes touch.
			volume.Priority = -(int)Math.Ceiling( Math.Log2( Math.Max( 1, bounds.Size.LengthSquared ) ) );
			_probeTextures.Add( volume, results[i] );
			volumes.Add( go );
		}
		_probeTextures.Finish();
		foreach ( var go in volumes )
			go.Enabled = true;
		lightingRoot.Enabled = true;
	}

	/// <param name="Counts">Probes per axis.</param>
	/// <param name="Positions">Probe positions.</param>
	/// <param name="Candidates">World lights that can reach the leaf.</param>
	/// <param name="Strengths">Per probe, per candidate: <see cref="BspFile.LightStrength"/>.</param>
	/// <param name="Selected">World lights the leaf lights models with directly, strongest first.</param>
	private sealed record LeafPlan( Vector3Int Counts, Vector3[] Positions, int[] Candidates, float[,] Strengths, int[] Selected );

	private static LeafPlan PlanLeaf( BspFile bsp, int leafIndex, float[] styles, bool[] eligible,
		System.Collections.Concurrent.ConcurrentDictionary<int, byte[]> pvsCache, BspLightingContext lighting )
	{
		var leaf = bsp.Leaves[leafIndex];
		var bounds = bsp.LeafBounds( leafIndex );
		var lights = bsp.WorldLights;
		var pvs = leaf.Cluster < 0 ? null : pvsCache.GetOrAdd( leaf.Cluster, bsp.ReadPvs );

		var candidates = new List<int>();
		for ( int index = 0; index < lights.Length; index++ )
		{
			if ( !eligible[index] )
				continue;
			var light = lights[index];
			if ( light.Type == SkyLight )
			{
				candidates.Add( index );
				continue;
			}
			float radius = ModelLighting.Radius( light );
			if ( light.Cluster >= 0 && BspFile.InPvs( pvs, light.Cluster )
				&& (light.Type == QuakeLight || (light.Origin - Vector3.Clamp( light.Origin, bounds.Mins, bounds.Maxs )).LengthSquared <= radius * radius) )
				candidates.Add( index );
		}

		var counts = ProbeCounts( bounds.Size, candidates.Count > 0 );
		var positions = new Vector3[counts.x * counts.y * counts.z];
		for ( int z = 0; z < counts.z; z++ )
			for ( int y = 0; y < counts.y; y++ )
				for ( int x = 0; x < counts.x; x++ )
					positions[x + counts.x * (y + counts.y * z)] = bounds.Mins + bounds.Size * new Vector3( (x + 0.5f) / counts.x, (y + 0.5f) / counts.y, (z + 0.5f) / counts.z );

		var strengths = new float[positions.Length, candidates.Count];
		var ranked = new List<(int Light, bool Sun, float Brightness)>();
		for ( int c = 0; c < candidates.Count; c++ )
		{
			var light = lights[candidates[c]];
			float brightest = 0;
			for ( int p = 0; p < positions.Length; p++ )
			{
				strengths[p, c] = bsp.LightStrength( light, positions[p], styles, lighting );
				brightest = Math.Max( brightest, strengths[p, c] * Vector3.Dot( light.Intensity, ModelLighting.Luminance ) );
			}
			if ( brightest > 0 )
				ranked.Add( (candidates[c], light.Type == SkyLight, brightest) );
		}
		var selected = ranked.OrderByDescending( x => x.Sun ).ThenByDescending( x => x.Brightness ).ThenBy( x => x.Light )
			.Take( ModelLightCount ).Select( x => x.Light ).ToArray();
		return new LeafPlan( counts, positions, [.. candidates], strengths, selected );
	}

	private static ModelProbeData BakeLeaf( BspFile bsp, LeafPlan plan, float[] styles, Vector3 sky, int[] bakeIndices )
	{
		var lights = bsp.WorldLights;
		var channelOf = new int[plan.Candidates.Length];
		Array.Fill( channelOf, -1 );
		Span<int> indices = stackalloc int[4];
		indices.Fill( -1 );
		int channels = 0;
		foreach ( var light in plan.Selected )
		{
			if ( bakeIndices[light] < 0 )
				continue;
			channelOf[Array.IndexOf( plan.Candidates, light )] = channels;
			indices[channels++] = bakeIndices[light];
		}

		var data = new ModelProbeData( plan.Counts );
		Span<Vector3> cube = stackalloc Vector3[6];
		Span<float> strengths = stackalloc float[4];
		for ( int p = 0; p < plan.Positions.Length; p++ )
		{
			bsp.AmbientCube( plan.Positions[p], sky, styles, cube );
			strengths.Clear();
			for ( int c = 0; c < plan.Candidates.Length; c++ )
			{
				float strength = plan.Strengths[p, c];
				if ( strength <= 0 )
					continue;
				var light = lights[plan.Candidates[c]];
				if ( channelOf[c] >= 0 )
				{
					strengths[channelOf[c]] = strength * IndexedLightScale( light );
					continue;
				}
				var direction = light.Type == SkyLight ? -light.Normal : (light.Origin - plan.Positions[p]).Normal;
				var color = light.Intensity * strength;
				for ( int side = 0; side < 6; side++ )
					cube[side] += color * Math.Max( 0, Vector3.Dot( direction, ModelLighting.Axes[side] ) );
			}
			data.Write( p, cube, indices, strengths );
		}
		return data;
	}

	/// <summary>Probes per axis, about one per 64 units and at most four, thinned on the densest axis to stay within budget.</summary>
	private static Vector3Int ProbeCounts( Vector3 size, bool hasDirectLights )
	{
		int budget = hasDirectLights ? 16 : 4;
		var counts = new Vector3Int( Count( size.x ), Count( size.y ), Count( size.z ) );
		while ( counts.x * counts.y * counts.z > budget )
		{
			int axis = -1;
			float spacing = float.MaxValue;
			for ( int candidate = 0; candidate < 3; candidate++ )
			{
				if ( counts[candidate] <= 1 || size[candidate] / counts[candidate] >= spacing )
					continue;
				axis = candidate;
				spacing = size[candidate] / counts[candidate];
			}
			counts[axis]--;
		}
		return counts;
		static int Count( float extent ) => Math.Clamp( (int)Math.Ceiling( extent / 64 ), 1, 4 );
	}

	/// <summary>Indexed lights keep their colour near 1 and move the scale into the probes' strengths, which are stored as halves.</summary>
	private static float IndexedLightScale( in BspWorldLight light )
	{
		float scale = light.Type switch
		{
			SkyLight => 1,
			BspWorldLightType.Surface => 10000,
			_ => light.Constant + light.Linear * 100 + light.Quadratic * 10000
		};
		if ( !float.IsFinite( scale ) || scale <= 0 )
			return 1;
		return light.Type == SkyLight ? scale : Math.Max( scale, Math.Max( light.Intensity.x, Math.Max( light.Intensity.y, light.Intensity.z ) ) );
	}

	/// <summary>
	/// Spawns the given world lights as indexed baked lights: each lights models only where a probe names it.
	/// Returns each world light's bake index, or -1.
	/// </summary>
	private static int[] CreateIndexedLights( BspFile bsp, GameObject root, float[] styles, int[] chosen )
	{
		var lights = bsp.WorldLights;
		var indices = new int[lights.Length];
		Array.Fill( indices, -1 );
		int next = 0;
		foreach ( int index in chosen )
		{
			var light = lights[index];
			int bake = next++;
			indices[index] = bake;
			float scale = IndexedLightScale( light );
			var go = new GameObject( false, $"indexed light {index}" )
			{
				Parent = root,
				IsStatic = true,
				LocalPosition = light.Origin,
				LocalRotation = light.Type == SkyLight ? Rotation.LookAt( light.Normal ) : Rotation.Identity
			};
			Light component;
			if ( light.Type == SkyLight )
				component = go.AddComponent<DirectionalLight>();
			else if ( light.Type == Spotlight )
			{
				// The probes already carry the cone. A spot rather than a point light gives its shadow one view, not six.
				go.LocalRotation = Rotation.LookAt( light.Normal );
				var spot = go.AddComponent<SpotLight>();
				spot.Radius = ModelLighting.Radius( light );
				// A 90 degree cone is a hemisphere: its shadow projection has no finite field of view, and the depth bias
				// (tan of the half angle) goes negative and erases every shadow. The probes keep the full cone.
				spot.ConeOuter = Math.Min( MathF.Acos( Math.Clamp( light.StopDot2, 0, 1 ) ) * 180 / MathF.PI, 80 );
				spot.ConeInner = Math.Min( MathF.Acos( Math.Clamp( light.StopDot, 0, 1 ) ) * 180 / MathF.PI, spot.ConeOuter );
				spot.Attenuation = light.Quadratic * 10000f / scale;
				component = spot;
			}
			else
			{
				var point = go.AddComponent<PointLight>();
				point.Radius = ModelLighting.Radius( light );
				bool surface = light.Type == BspWorldLightType.Surface;
				point.ConstantAttenuation = surface ? 0 : light.Constant / scale;
				point.LinearAttenuation = surface ? 0 : light.Linear / scale;
				point.Attenuation = (surface ? 1 : light.Quadratic) * 10000f / scale;
				component = point;
			}
			component.BakeLightIndex = bake;
			float intensity = (light.Type == SkyLight ? styles[light.Style] : 1) / scale;
			component.LightColor = new Color( light.Intensity.x * intensity, light.Intensity.y * intensity, light.Intensity.z * intensity );
			component.Shadows = false;
			component.Contribution = MapLightContribution;
			component.FogMode = Light.FogInfluence.Disabled;
			var source = go.AddComponent<SourceIndexedLight>();
			source.Intensity = light.Intensity;
			source.Constant = light.Constant;
			source.Linear = light.Linear;
			source.Quadratic = light.Quadratic;
			source.Reach = light.Type == SkyLight ? 0 : ModelLighting.Radius( light );
			go.Enabled = true;
		}
		return indices;
	}
}
