using Marathon.Formats;

namespace Marathon;

/// <summary>
/// What a material of the ground is made of: tiling layers laid flat over the world, and how much of each a patch's
/// blend map asks for. Found by running the material's own shader on test pictures, one layer lit at a time.
/// </summary>
internal sealed class GroundBake
{
	const uint None = 0xFFFFFFFF;
	const string Shader = "shaders/marathon_ground.shader";
	public const int MaxLayers = 4;

	public sealed class Layer
	{
		public uint Color = None, Normal = None;
		/// <summary>Repeats a metre.</summary>
		public float Repeats;
		/// <summary>What the layer's colour is multiplied by for each of the blend maps tried.</summary>
		public readonly Vector3[] Weights = new Vector3[Probes];
	}

	/// <summary>An empty blend map, then each channel full, then each half full.</summary>
	const int Probes = 9;

	public readonly List<Layer> Layers = new();
	/// <summary>Laid on from the sides as well as from above: read twice.</summary>
	public bool Steep;
	/// <summary>Colour that comes from no layer, and the smoothness and metalness, for each of them.</summary>
	public readonly Vector3[] Base = new Vector3[Probes];
	public readonly float[] Smooth = new float[Probes], Metal = new float[Probes];

	static DxilRunner.Image Solid( float r, float g, float b, float a ) => new( 1, 1, [[r, g, b, a]] );

	public static GroundBake Make( MarathonMount mount, uint hash )
	{
		var (shader, material) = MaterialBake.Program( mount, hash );
		if ( shader is null ) return null;
		var textures = GearModelLoader.MaterialTextures( mount, hash );
		TigerTexture? Info( int slot ) => slot >= 0 && slot < textures.Length ? mount.TextureInfo( textures[slot] ) : null;
		var plan = new DxilRunner.Plan( shader, [0, 1, 2, 4, 5, 6, 8, 9] );
		const float Blend = 500; // coordinates the world's never reach
		static float Mixed( int probe, int channel ) => probe == channel + 1 ? 1 : probe == channel + 5 ? 0.5f : 0;
		var probes = Enumerable.Range( 0, Probes )
			.Select( i => Solid( Mixed( i, 0 ), Mixed( i, 1 ), Mixed( i, 2 ), Mixed( i, 3 ) ) )
			.Append( Solid( 0.5f, 0.5f, 0.5f, 0.5f ) ).ToArray();
		DxilRunner.Image flat = Solid( 0.5f, 0.5f, 1, 0.5f ), grey = Solid( 0.5f, 0.5f, 0.5f, 0.5f );

		var bake = new GroundBake();
		var seen = new List<(int Slot, float U)>();
		(Vector3 Color, float Smooth, float Metal) Run( float x, int probe, int lit )
		{
			seen.Clear();
			float[] zero = [0], one = [1];
			var runner = new DxilRunner( shader, 2, plan )
			{
				Stand = ( slot, u, v ) =>
				{
					if ( u > Blend / 2 ) return probes[probe];
					seen.Add( (slot, u) );
					if ( Info( slot ) is not { } info ) return grey;
					return !info.IsSrgb ? info.Format == 98 ? flat : grey : slot == lit ? Solid( 1, 1, 1, 0.5f ) : Solid( 0, 0, 0, 0.5f );
				},
				Texture = _ => null
			};
			runner.Constants[0] = material.Constants;
			runner.Inputs[0] = [[x], zero, zero, one];
			runner.Inputs[1] = [[Blend], [Blend], zero, one];
			runner.Inputs[2] = [zero, zero, one, zero];
			runner.Inputs[3] = [one, zero, zero, one];
			runner.Inputs[4] = [zero, one, zero, one];
			runner.Inputs[5] = [zero, zero, one, zero]; // for cliffs: how much of the side, the front and the top shows
			runner.Run();
			float Out( int channel, float missing ) => runner.Outputs[channel] is { } o && float.IsFinite( o[0] ) ? o[0] : missing;
			var n = new Vector3( Out( 4, 0.5f ), Out( 5, 0.5f ), Out( 6, 1 ) ) * 2 - 1;
			return (new Vector3( Out( 0, 0 ), Out( 1, 0 ), Out( 2, 0 ) ), Math.Clamp( n.Length * 4 - 3, 0, 1 ), Math.Clamp( Out( 8, 0 ), 0, 1 ));
		}

		// Layers without a share of the blend are skipped, so give them all one.
		Run( 0, Probes, -1 );
		var at = seen.ToArray();
		Run( 0.25f, Probes, -1 );
		var slots = new List<int>();
		for ( int i = 0; i < Math.Min( at.Length, seen.Count ); i++ )
		{
			var (slot, u) = seen[i];
			if ( Info( slot ) is not { } info ) continue;
			if ( info.IsSrgb && !slots.Contains( slot ) )
			{
				slots.Add( slot );
				bake.Layers.Add( new Layer { Color = textures[slot], Repeats = (u - at[i].U) * 4 } );
			}
			else if ( info.Format == 98 && bake.Layers.LastOrDefault() is { Normal: None } layer ) layer.Normal = textures[slot];
		}
		bake.Steep = slots.Any( slot => at.Count( s => s.Slot == slot ) > 1 );
		for ( int p = 0; p < Probes; p++ )
		{
			(bake.Base[p], bake.Smooth[p], bake.Metal[p]) = Run( 0, p, -1 );
			for ( int l = 0; l < slots.Count; l++ ) bake.Layers[l].Weights[p] = Run( 0, p, slots[l] ).Color - bake.Base[p];
		}
		return bake;
	}

	/// <param name="blend">The blend maps of the whole map, side by side.</param>
	public Material Build( MarathonMount mount, uint hash, Texture blend )
	{
		if ( Layers.Count == 0 ) return null;
		var material = Material.Create( $"marathon_ground_{hash:x8}", Shader );
		if ( material is null ) return null;
		material.Set( "Blend", blend );
		material.Set( "Steep", Steep ? 1f : 0f );

		// The first is the one that shows where the blend map is empty.
		var layers = Layers.OrderByDescending( x => x.Weights[0].Length ).Take( MaxLayers ).ToList();
		Vector4 repeats = default, normals = default, sharp = default, smooth = default, metal = default;
		for ( int i = 0; i < MaxLayers; i++ )
		{
			var layer = i < layers.Count ? layers[i] : null;
			int probe = i == 0 || layer is null ? 0 : Enumerable.Range( 1, 4 ).MaxBy( p => layer.Weights[p].Length );
			if ( i > 0 && layer is not null && layer.Weights[probe].Length < 0.01f ) layer = null;
			var normal = layer is null ? null : mount.LoadTexture( layer.Normal );
			material.Set( $"Color{i}", (layer is null ? null : mount.LoadTexture( layer.Color )) ?? Texture.White );
			material.Set( $"Normal{i}", normal ?? Texture.White );
			material.Set( $"Tint{i}", layer?.Weights[probe] ?? Vector3.Zero );
			material.Set( $"Offset{i}", layer is null ? Vector3.Zero : Base[probe] );
			if ( i > 0 ) material.Set( $"Channel{i}", layer is null ? Vector4.Zero : new Vector4( probe == 1 ? 1 : 0, probe == 2 ? 1 : 0, probe == 3 ? 1 : 0, probe == 4 ? 1 : 0 ) );
			repeats[i] = layer?.Repeats ?? 1;
			normals[i] = normal is null ? 0 : 1;
			// Wetness and the like come in evenly; soil and gravel at their high points first.
			float half = layer is null || i == 0 ? 0.5f : layer.Weights[probe + 4].Length / layer.Weights[probe].Length;
			sharp[i] = MathF.Abs( half - 0.5f ) < 0.1f ? 0 : 1;
			smooth[i] = Smooth[probe];
			metal[i] = Metal[probe];
		}
		material.Set( "Repeats", repeats );
		material.Set( "HasNormal", normals );
		material.Set( "Sharp", sharp );
		material.Set( "Smooth", smooth );
		material.Set( "Metal", metal );
		return material;
	}
}
