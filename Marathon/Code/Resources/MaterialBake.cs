using Marathon.Formats;

namespace Marathon;

/// <summary>
/// What a game material looks like, found by running its own pixel shader over the texture square.
/// Most turn out to be one of the game's textures with a tint, or a plain colour; only the rest
/// need a picture of their own.
///
/// The game's shaders write: 0 colour; 1 normal, its length holding the smoothness; 2 metalness in
/// red and, in green, light given off (above a half) or occlusion (below).
/// </summary>
internal sealed class MaterialBake
{
	/// <summary>Raise when the result of baking changes.</summary>
	internal const int Version = 9;
	const int Tile = 64, Size = 256, FineSize = 512;

	public uint Color = None, Normal = None;
	public Vector3 Scale = Vector3.One, Offset;
	public float Metalness, Smoothness, Glow = 0.5f;
	public bool Cutout;
	/// <summary>Laid over what is behind it, by an opacity taken from the colour texture's alpha (or red) channel.</summary>
	public bool Blended, OpacityInRed;
	/// <summary>Made in a hurry, with pictures of a quarter of their size. Not stored.</summary>
	public bool Rough { get; private set; }
	public float OpacityScale, OpacityOffset = 1;
	/// <summary>Light that isn't drawn at all until the running game turns it on: cloaks, shields and other effects.</summary>
	public bool Hidden;
	/// <summary>DDS files, where the material needs its own: colour, normal and surface (metalness, smoothness, glow).</summary>
	public byte[] ColorFile, NormalFile, SurfaceFile;

	/// <summary>
	/// One of the game's textures in place of a surface file: metalness from its red, smoothness from its alpha,
	/// each as scale and offset; and glow from the alpha of <see cref="Color"/>.
	/// </summary>
	public uint Surface = None;
	public Vector2 MetalFit, SmoothFit, GlowFit;

	const uint None = 0xFFFFFFFF;

	/// <summary>The pixels of one square, one array per quantity.</summary>
	/// <remarks>The arrays are borrowed until it is disposed.</remarks>
	/// <param name="size">A power of two, as the pool's arrays are that long exactly.</param>
	sealed class Pixels( int size ) : IDisposable
	{
		public readonly int Size = size;
		public readonly float[][] Channels = Enumerable.Range( 0, 9 ).Select( _ => Borrow( size * size ) ).ToArray();

		public static float[] Borrow( int length )
		{
			var array = System.Buffers.ArrayPool<float>.Shared.Rent( length );
			if ( array.Length != length ) return new float[length];
			Array.Clear( array );
			return array;
		}

		public void Dispose()
		{
			foreach ( var channel in Channels ) System.Buffers.ArrayPool<float>.Shared.Return( channel );
		}

		public const int Red = 0, Green = 1, Blue = 2, X = 3, Y = 4, Metal = 5, Smooth = 6, Glow = 7, Opaque = 8;

		public float Mean( int c ) => Channels[c].Average();
		public float Spread( int c )
		{
			float mean = Mean( c ), sum = 0;
			foreach ( var v in Channels[c] ) sum += (v - mean) * (v - mean);
			return MathF.Sqrt( sum / Channels[c].Length );
		}

		/// <summary>Gives pixels that aren't there the average of those that are, so edges don't darken.</summary>
		public void FillClear()
		{
			var opaque = Channels[Opaque];
			float all = opaque.Sum();
			if ( all < 0.01f ) return;
			for ( int c = 0; c < Opaque; c++ )
			{
				float mean = 0;
				for ( int i = 0; i < opaque.Length; i++ ) mean += Channels[c][i] * opaque[i];
				for ( int i = 0; i < opaque.Length; i++ ) if ( opaque[i] < Least ) Channels[c][i] = mean / all;
			}
		}
		public const float Least = 0.04f;
	}

	/// <summary>Paints a material can hold: side by side along U, in two rows along V. Number = column + row x columns.</summary>
	public const int PaintColumns = 8, PaintRows = 2;

	/// <summary>
	/// Whether what the shader gives as alpha is how much of the background stays (blend states 9A and
	/// 9B, which every marking uses) and its other values are already multiplied by the opacity.
	/// </summary>
	static bool LeavesBackground( byte[] material ) => material[0x30] is 0x9A or 0x9B;

	/// <summary>
	/// Whether the material is a paint box: its shader takes the whole part of U as the number of a
	/// paint, so one material colours every panel of a robot or a crate.
	/// </summary>
	public static bool HasPaints( MarathonMount mount, uint hash, uint[] textures, bool blended )
	{
		var key = $"marathon-paints-{Version}-{mount.PackageKey}-{hash:x8}";
		try { if ( FileSystem.Cache?.Get( key ) is { Length: 1 } saved ) return saved[0] != 0; }
		catch ( Exception ) { }

		bool paints = false;
		try
		{
			var (shader, material) = Program( mount, hash );
			if ( shader is not null )
			{
				using var plan = PlanFor( shader );
				bool inverted = blended && LeavesBackground( mount.ReadTag( hash ) );
				var rows = new Pixels[PaintRows];
				using var find = new ShaderImages.Set( mount, textures, 256 );
				for ( int r = 0; r < PaintRows; r++ )
					Run( shader, plan, material, find.Get, rows[r] = new Pixels( Tile ), 0, 0, Tile, blended, -1 - r, inverted );
				const int Step = Tile / PaintColumns;
				float Mean( int channel, int paint )
				{
					float sum = 0;
					for ( int i = 0; i < Tile * Tile; i++ ) if ( i % Tile / Step == paint % PaintColumns ) sum += rows[paint / PaintColumns].Channels[channel][i];
					return sum / (Tile * Step);
				}
				for ( int c = Pixels.Red; c <= Pixels.Opaque; c++ )
					for ( int p = 1; p < PaintColumns * PaintRows; p++ ) paints |= MathF.Abs( Mean( c, p ) - Mean( c, 0 ) ) > 0.01f;
				foreach ( var row in rows ) row.Dispose();
			}
		}
		catch ( NotSupportedException ) { }
		catch ( Exception e ) { Log.Info( $"Marathon: material {hash:x8} couldn't be checked for paints: {e.Message}" ); }
		try { FileSystem.Cache?.Set( key, [paints ? (byte)1 : (byte)0] ); }
		catch ( Exception ) { }
		return paints;
	}

	internal static (Dxil Shader, DxilMaterial Material) Program( MarathonMount mount, uint hash, Dictionary<uint, float> values = null )
	{
		if ( mount.ReadTag( hash ) is not { Length: > 0x2D8 } data ) return default;
		var material = new DxilMaterial( data, values, mount.ReadTagData );
		return mount.ReadTagData( material.Shader ) is { } code ? (Dxil.Read( code ), material) : default;
	}

	/// <summary>Only what <see cref="Run"/> reads.</summary>
	static DxilRunner.Plan PlanFor( Dxil shader ) => new( shader, [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 11] );

	/// <summary>Null when the shader can't be run.</summary>
	/// <param name="fine">With a colour picture of twice the size, for labels on walls.</param>
	/// <param name="hurry">Make a <see cref="Rough"/> one if it isn't stored and needs pictures of its own.</param>
	public static MaterialBake Of( MarathonMount mount, uint hash, uint[] textures, bool blended, int paint = 0, Dictionary<uint, float> values = null, bool hurry = false, bool fine = false )
	{
		var chosen = values is null ? "" : string.Concat( values.Select( x => $"-{x.Key:x8}={x.Value}" ) );
		var key = $"marathon-material-{Version}-{mount.PackageKey}-{hash:x8}{(blended ? "b" : "")}{(paint > 0 ? $"p{paint}" : "")}{chosen}";
		string fineKey = key + "f";
		try
		{
			if ( fine && FileSystem.Cache?.Get( fineKey ) is { Length: > 1 } best ) return Read( best );
			if ( FileSystem.Cache?.Get( key ) is { Length: > 0 } saved )
			{
				var known = saved.Length == 1 ? null : Read( saved );
				if ( !fine || known?.ColorFile is null ) return known;
				if ( hurry )
				{
					known.Rough = true;
					return known;
				}
			}
		}
		catch ( Exception ) { } // made by another version: bake again

		MaterialBake bake = null;
		try { bake = Make( mount, hash, textures, blended, paint, values, hurry ? Tile : Size, fine && !hurry ? FineSize : 0 ); }
		catch ( NotSupportedException ) { } // a few shaders have loops
		catch ( Exception e ) { Log.Info( $"Marathon: material {hash:x8} couldn't be run: {e.Message}" ); }
		if ( hurry && bake is not null && (bake.ColorFile ?? bake.NormalFile ?? bake.SurfaceFile) is not null )
		{
			bake.Rough = true;
			return bake;
		}
		try { FileSystem.Cache?.Set( fine && bake?.ColorFile is not null ? fineKey : key, bake is null ? [0] : bake.Write() ); }
		catch ( Exception ) { } // no room: it will be baked again next time
		return bake;
	}

	static MaterialBake Make( MarathonMount mount, uint hash, uint[] textures, bool blended, int paint, Dictionary<uint, float> values, int size = Size, int colorSize = 0 )
	{
		var (shader, material) = Program( mount, hash, values );
		if ( shader is null ) return null;
		using var plan = PlanFor( shader );
		using var find = new ShaderImages.Set( mount, textures, 256 );

		bool inverted = blended && LeavesBackground( mount.ReadTag( hash ) );
		using var small = new Pixels( Tile );
		Run( shader, plan, material, find.Get, small, 0, 0, Tile, blended, paint, inverted );
		if ( inverted ) small.FillClear();

		var bake = new MaterialBake
		{
			Metalness = small.Mean( Pixels.Metal ),
			Smoothness = small.Mean( Pixels.Smooth ),
			Glow = small.Mean( Pixels.Glow ),
			Scale = Vector3.Zero,
			Offset = new Vector3( small.Mean( Pixels.Red ), small.Mean( Pixels.Green ), small.Mean( Pixels.Blue ) ),
		};
		// A material that is thrown away everywhere is waiting for something from the running game.
		float solid = small.Mean( Pixels.Opaque );
		bake.Hidden = solid < 0.004f && (blended || bake.Glow > 0.6f);
		bake.Blended = blended;
		bake.Cutout = !blended && solid is > 0.03f and < 0.99f;
		if ( bake.Hidden ) return bake;

		var kinds = textures.Distinct().Select( t => (Tag: t, Info: mount.TextureInfo( t )) ).Where( t => t.Info is not null ).ToArray();
		bool ownColor = bake.Cutout;
		if ( MathF.Max( small.Spread( Pixels.Red ), MathF.Max( small.Spread( Pixels.Green ), small.Spread( Pixels.Blue ) ) ) > 0.012f && !ownColor )
		{
			var colors = kinds.Where( t => t.Info.Value.IsSrgb && t.Info.Value.Width >= 256 ).Select( t => t.Tag );
			if ( Closest( mount, small, colors, [Pixels.Red, Pixels.Green, Pixels.Blue], 0.02f ) is { } fit )
				(bake.Color, bake.Scale, bake.Offset) = (fit.Tag, fit.Scale, fit.Offset);
			else ownColor = true;
		}

		if ( blended && !ownColor )
		{
			float vary = small.Spread( Pixels.Opaque );
			(bake.OpacityScale, bake.OpacityOffset) = (0, solid);
			if ( vary > 0.012f )
			{
				// The opacity has to come from the colour's own texture, or from any mask when the colour is plain.
				var masks = bake.Color != None ? new[] { bake.Color } : kinds.Where( t => t.Info.Value.Width >= 256 ).Select( t => t.Tag );
				var alpha = Closest( mount, small, masks, [Pixels.Opaque], 0.03f, 3 );
				var red = Closest( mount, small, masks, [Pixels.Opaque], 0.03f, 0 );
				if ( (alpha ?? red) is { } mask )
				{
					bake.OpacityInRed = alpha is null;
					(bake.Color, bake.OpacityScale, bake.OpacityOffset) = (mask.Tag, mask.Scale.x, mask.Offset.x);
				}
				else ownColor = true;
			}
		}

		// Guns and people, seen from close by, whose surface is worth a texture of its full size.
		bool detailed = !blended && kinds.Length >= 3 && mount.TextureInfo( textures[0] ) is { Format: 99 } && mount.TextureInfo( textures[1] ) is { Format: 98 };
		bool ownNormal = false;
		if ( MathF.Max( small.Spread( Pixels.X ), small.Spread( Pixels.Y ) ) > 0.01f )
		{
			var normals = kinds.Where( t => t.Info.Value.Format is 98 or 83 or 84 && t.Info.Value.Width >= 256 ).Select( t => t.Tag );
			if ( Closest( mount, small, normals, [Pixels.X, Pixels.Y], 0.02f ) is { } fit && MathF.Abs( fit.Scale.x - 2 ) < 0.6f && MathF.Abs( fit.Scale.y - 2 ) < 0.6f ) bake.Normal = fit.Tag;
			else ownNormal = true;
		}
		bool ownSurface = small.Spread( Pixels.Metal ) > 0.03f || small.Spread( Pixels.Smooth ) > 0.03f || small.Spread( Pixels.Glow ) > 0.03f;
		if ( ownSurface && !ownColor && detailed && FitSurface( mount, small, bake, kinds.Where( t => !t.Info.Value.IsSrgb && t.Info.Value.Width >= 256 ).Select( t => t.Tag ) ) ) ownSurface = false;
		if ( !ownColor && !ownNormal && !ownSurface ) return bake;

		using var own = size == Tile ? null : new Pixels( size );
		var large = own ?? small;
		if ( size > Tile )
		{
			for ( int y = 0; y < size; y += Tile )
				for ( int x = 0; x < size; x += Tile )
					Run( shader, plan, material, find.Get, large, x, y, size, blended, paint, inverted );
			if ( inverted ) large.FillClear();
		}

		byte[] Picture( Func<int, (float, float, float, float)> pixel, int size, uint format )
		{
			var p = Pixels.Borrow( size * size * 4 );
			for ( int i = 0; i < size * size; i++ ) (p[i * 4], p[i * 4 + 1], p[i * 4 + 2], p[i * 4 + 3]) = pixel( i );
			var file = BlockEncoder.Dds( p, size, format );
			System.Buffers.ArrayPool<float>.Shared.Return( p );
			return file;
		}
		var c = large.Channels;
		if ( ownColor )
		{
			(bake.Color, bake.Scale, bake.Offset) = (None, Vector3.One, Vector3.Zero);
			(bake.OpacityInRed, bake.OpacityScale, bake.OpacityOffset) = (false, 1, 0);
			float Stored( float v ) => BlockPixels.ToSrgb( Math.Clamp( v, 0, 1 ) );
			Pixels picture = null;
			int across = colorSize > size && HasEdges( c, size ) ? colorSize : size;
			if ( across > size )
			{
				using var colorPlan = new DxilRunner.Plan( shader, [0, 1, 2, 3] );
				using var fine = new ShaderImages.Set( mount, textures, across );
				picture = new Pixels( across );
				for ( int y = 0; y < across; y += Tile )
					for ( int x = 0; x < across; x += Tile )
						Run( shader, colorPlan, material, fine.Get, picture, x, y, across, blended, paint, inverted );
				if ( inverted ) picture.FillClear();
				c = picture.Channels;
			}
			bake.ColorFile = Picture( i => (Stored( c[Pixels.Red][i] ), Stored( c[Pixels.Green][i] ), Stored( c[Pixels.Blue][i] ), c[Pixels.Opaque][i]), across, bake.Cutout || blended ? 78u : 72u );
			picture?.Dispose();
		}
		c = large.Channels;
		if ( ownNormal ) bake.NormalFile = Picture( i => (c[Pixels.X][i] * 0.5f + 0.5f, c[Pixels.Y][i] * 0.5f + 0.5f, 1, 1), size, 83 );
		if ( ownSurface ) bake.SurfaceFile = Picture( i => (c[Pixels.Metal][i], c[Pixels.Smooth][i], c[Pixels.Glow][i], 1), size, 71 );
		return bake;
	}

	/// <summary>Whether a colour picture has lettering, stripes or the like, which a larger one would sharpen.</summary>
	static bool HasEdges( float[][] c, int size )
	{
		int edges = 0;
		for ( int channel = Pixels.Red; channel <= Pixels.Blue; channel++ )
			for ( int i = 1; i < size * size; i++ )
				if ( i % size != 0 && MathF.Abs( BlockPixels.ToSrgb( Math.Clamp( c[channel][i], 0, 1 ) ) - BlockPixels.ToSrgb( Math.Clamp( c[channel][i - 1], 0, 1 ) ) ) > 0.08f ) edges++;
		return edges > size * size / 200;
	}

	/// <summary>Looks for the texture that metalness, smoothness and glow are read from.</summary>
	static bool FitSurface( MarathonMount mount, Pixels pixels, MaterialBake bake, IEnumerable<uint> tags )
	{
		static Vector2 Line( (uint, Vector3 Scale, Vector3 Offset) fit ) => new( fit.Scale.x, fit.Offset.x );
		bool Varies( int channel ) => pixels.Spread( channel ) > 0.03f;

		var candidates = tags.ToArray();
		uint surface = None;
		(bake.MetalFit, bake.SmoothFit, bake.GlowFit) = (new( 0, bake.Metalness ), new( 0, bake.Smoothness ), new( 0, bake.Glow ));
		if ( Varies( Pixels.Smooth ) )
		{
			if ( Closest( mount, pixels, candidates, [Pixels.Smooth], 0.05f, 3 ) is not { } fit ) return false;
			(surface, bake.SmoothFit) = (fit.Tag, Line( fit ));
		}
		if ( Varies( Pixels.Metal ) )
		{
			if ( Closest( mount, pixels, surface == None ? candidates : [surface], [Pixels.Metal], 0.05f ) is not { } fit ) return false;
			(surface, bake.MetalFit) = (fit.Tag, Line( fit ));
		}
		if ( Varies( Pixels.Glow ) )
		{
			if ( bake.Color == None || Closest( mount, pixels, [bake.Color], [Pixels.Glow], 0.05f, 3 ) is not { } fit ) return false;
			bake.GlowFit = Line( fit );
		}
		bake.Surface = surface == None ? candidates.FirstOrDefault( None ) : surface;
		return bake.Surface != None;
	}

	/// <summary>
	/// Runs one tile of a square of <paramref name="full"/> pixels a side, facing straight on, in one
	/// paint; -1 lays the paints of the first row side by side, -2 those of the second.
	/// </summary>
	/// <param name="inverted">See <see cref="LeavesBackground"/>.</param>
	static void Run( Dxil shader, DxilRunner.Plan plan, DxilMaterial material, Func<int, DxilRunner.Image> textures, Pixels to, int left, int top, int full, bool blended, int paint, bool inverted = false )
	{
		var u = new float[Tile * Tile];
		var v = new float[Tile * Tile];
		for ( int i = 0; i < u.Length; i++ )
		{
			u[i] = (left + i % Tile + 0.5f) / full;
			v[i] = (top + i / Tile + 0.5f) / full;
		}
		float[] across = u, down = v;
		if ( paint != 0 )
		{
			across = new float[u.Length];
			if ( paint < 0 ) for ( int i = 0; i < u.Length; i++ ) u[i] = u[i] * PaintColumns - (across[i] = MathF.Floor( u[i] * PaintColumns ));
			for ( int i = 0; i < u.Length; i++ ) across[i] = u[i] + (paint < 0 ? across[i] : paint % PaintColumns);
			int row = paint < 0 ? -1 - paint : paint / PaintColumns;
			if ( row > 0 ) down = v.Select( x => x + row ).ToArray();
		}
		float[] zero = [0], one = [1];
		var runner = new DxilRunner( shader, Tile, plan ) { Texture = textures };
		runner.Constants[0] = material.Constants;
		if ( blended )
		{
			// What the frame gives to glass and light: an exposure of 1, and no fading out in front of the camera.
			runner.Constants[13] = [0, 0, 0, 0, 1, 1, 1, 1];
			var thing = runner.Constants[3] = new float[16 * 4];
			thing[15 * 4 + 1] = 1;
		}
		runner.Inputs[0] = [zero, zero, one, zero]; // normal, tangent, bitangent
		runner.Inputs[1] = [one, zero, zero, one];
		runner.Inputs[2] = [zero, one, zero, zero];
		runner.Inputs[3] = [across, down, across, down];            // texture coordinates
		runner.Inputs[4] = [u, v, zero, one];       // positions in the world and the object, then the object's normal
		runner.Inputs[5] = [u, v, zero, one];
		runner.Inputs[6] = [zero, zero, one, one];
		runner.Inputs[7] = [u, v, zero, one];
		runner.Run();

		float Out( int channel, int i, float missing ) => runner.Outputs[channel] is { } o ? o[o.Length == 1 ? 0 : i] is var x && float.IsFinite( x ) ? x : missing : missing;
		for ( int i = 0; i < u.Length; i++ )
		{
			int at = (top + i / Tile) * to.Size + left + i % Tile;
			// Each target has its own share of the background in its alpha.
			float Share( int target ) => inverted ? Math.Clamp( 1 - Out( target * 4 + 3, i, 0 ), 0, 1 ) : 1;
			float opaque = Share( 0 ), bent = Share( 1 ), made = Share( 2 );
			for ( int c = 0; c < 3; c++ ) to.Channels[c][at] = MathF.Max( 0, Out( c, i, 0.2f ) ) / MathF.Max( opaque, Pixels.Least );
			var n = bent < Pixels.Least ? Vector3.Up : new Vector3( Out( 4, i, 0.5f ), Out( 5, i, 0.5f ), Out( 6, i, 1 ) ) / bent * 2 - 1;
			float length = MathF.Max( n.Length, 0.001f );
			to.Channels[Pixels.X][at] = n.x / length;
			to.Channels[Pixels.Y][at] = n.y / length;
			to.Channels[Pixels.Metal][at] = Math.Clamp( Out( 8, i, 0 ) / MathF.Max( made, Pixels.Least ), 0, 1 );
			to.Channels[Pixels.Smooth][at] = Math.Clamp( length * 4 - 3, 0, 1 );
			to.Channels[Pixels.Glow][at] = made < Pixels.Least ? 0.5f : Math.Clamp( Out( 9, i, 0.5f ) / made, 0, 1 );
			bool cut = runner.Discarded is { } gone && BitConverter.SingleToInt32Bits( gone[gone.Length == 1 ? 0 : i] ) != 0;
			to.Channels[Pixels.Opaque][at] = cut ? 0 : inverted ? opaque : blended ? Math.Clamp( Out( 3, i, 1 ), 0, 1 ) : 1;
		}
	}

	/// <summary>The texture that, scaled and shifted by channel, gives these pixels; null if none comes close.</summary>
	static (uint Tag, Vector3 Scale, Vector3 Offset)? Closest( MarathonMount mount, Pixels pixels, IEnumerable<uint> tags, int[] channels, float allowed, int first = 0 )
	{
		(uint, Vector3, Vector3)? best = null;
		float spread = channels.Max( pixels.Spread );
		float least = MathF.Max( allowed, spread * 0.12f );
		foreach ( var tag in tags )
		{
			using var held = new ShaderImages.Set( mount, [tag], 256 );
			if ( held.Get( 0 ) is not { } image ) continue;
			int mip = 0;
			while ( image.Width >> mip > Tile && mip < image.Mips.Length - 1 ) mip++;
			int w = Math.Max( 1, image.Width >> mip ), h = Math.Max( 1, image.Height >> mip );
			var texels = image.Mips[mip];
			Vector3 scale = default, offset = default;
			float worst = 0;
			for ( int k = 0; k < channels.Length; k++ )
			{
				double sx = 0, sy = 0, xx = 0, xy = 0, yy = 0, n = Tile * Tile;
				for ( int y = 0; y < Tile; y++ )
					for ( int x = 0; x < Tile; x++ )
					{
						double a = texels[(y * h / Tile * w + x * w / Tile) * 4 + first + k], b = pixels.Channels[channels[k]][y * Tile + x];
						sx += a; sy += b; xx += a * a; xy += a * b; yy += b * b;
					}
				double vx = xx / n - sx * sx / n / n, vy = yy / n - sy * sy / n / n, both = xy / n - sx * sy / n / n;
				double slope = vx < 1e-8 ? 0 : both / vx;
				worst = MathF.Max( worst, (float)Math.Sqrt( Math.Max( 0, vy - slope * both ) ) );
				scale[k] = (float)slope;
				offset[k] = (float)((sy - slope * sx) / n);
			}
			if ( worst < least ) { least = worst; best = (tag, scale, offset); }
		}
		return best;
	}

	byte[] Write()
	{
		using var stream = new MemoryStream();
		using var w = new BinaryWriter( stream );
		w.Write( Color );
		w.Write( Normal );
		foreach ( var v in new[] { Scale.x, Scale.y, Scale.z, Offset.x, Offset.y, Offset.z, Metalness, Smoothness, Glow, OpacityScale, OpacityOffset } ) w.Write( v );
		w.Write( Surface );
		foreach ( var v in new[] { MetalFit, SmoothFit, GlowFit } ) { w.Write( v.x ); w.Write( v.y ); }
		foreach ( var v in new[] { Cutout, Blended, OpacityInRed, Hidden } ) w.Write( v );
		foreach ( var file in new[] { ColorFile, NormalFile, SurfaceFile } )
		{
			w.Write( file?.Length ?? 0 );
			if ( file is not null ) w.Write( file );
		}
		w.Flush();
		return stream.ToArray();
	}

	static MaterialBake Read( byte[] data )
	{
		using var r = new BinaryReader( new MemoryStream( data ) );
		byte[] File() => r.ReadInt32() is > 0 and var n ? r.ReadBytes( n ) : null;
		Vector3 Vector() => new( r.ReadSingle(), r.ReadSingle(), r.ReadSingle() );
		Vector2 Fit() => new( r.ReadSingle(), r.ReadSingle() );
		return new MaterialBake
		{
			Color = r.ReadUInt32(),
			Normal = r.ReadUInt32(),
			Scale = Vector(),
			Offset = Vector(),
			Metalness = r.ReadSingle(),
			Smoothness = r.ReadSingle(),
			Glow = r.ReadSingle(),
			OpacityScale = r.ReadSingle(),
			OpacityOffset = r.ReadSingle(),
			Surface = r.ReadUInt32(),
			MetalFit = Fit(),
			SmoothFit = Fit(),
			GlowFit = Fit(),
			Cutout = r.ReadBoolean(),
			Blended = r.ReadBoolean(),
			OpacityInRed = r.ReadBoolean(),
			Hidden = r.ReadBoolean(),
			ColorFile = File(),
			NormalFile = File(),
			SurfaceFile = File(),
		};
	}
}
