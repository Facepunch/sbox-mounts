namespace IdTech3.jedi;

public abstract partial class JediMount
{
	private Model effectQuad;
	private readonly Dictionary<string, Material> effectMaterials = new( StringComparer.OrdinalIgnoreCase );

	internal Model EffectQuad()
	{
		if ( effectQuad != null )
			return effectQuad;
		var material = LoadMaterial( "gfx/effects/whiteGlow" );
		var vertices = new[]
		{
			new Vertex( new Vector3( 0, -1, -1 ), Vector3.Forward, Vector3.Left, new Vector4( 0, 1, 0, 0 ) ),
			new Vertex( new Vector3( 0, 1, -1 ), Vector3.Forward, Vector3.Left, new Vector4( 1, 1, 0, 0 ) ),
			new Vertex( new Vector3( 0, 1, 1 ), Vector3.Forward, Vector3.Left, new Vector4( 1, 0, 0, 0 ) ),
			new Vertex( new Vector3( 0, -1, 1 ), Vector3.Forward, Vector3.Left, new Vector4( 0, 0, 0, 0 ) )
		};
		var mesh = new Mesh( material );
		mesh.CreateVertexBuffer<Vertex>( 4, vertices );
		mesh.CreateIndexBuffer( 6, new[] { 0, 1, 2, 0, 2, 3 } );
		mesh.Bounds = new BBox( new Vector3( -.1f, -1, -1 ), new Vector3( .1f, 1, 1 ) );
		return effectQuad = Model.Builder.WithName( "jediacademy/effect_quad" ).AddMesh( mesh ).Create();
	}

	internal Material EffectMaterial( string shader, Texture texture, int frame )
	{
		string key = shader + ":" + frame;
		if ( effectMaterials.TryGetValue( key, out var material ) )
			return material;
		material = LoadMaterial( shader ).CreateCopy( "jediacademy/fx/" + key );
		material.SetFeature( "F_JKA_CULL", 1 );
		material.Set( "g_tColor", texture );
		material.Set( "g_nJkaLit", 0 );
		return effectMaterials[key] = material;
	}
	private readonly Dictionary<string, Texture> effectDecals = new( StringComparer.OrdinalIgnoreCase );
	internal Texture EffectDecalTexture( string shader )
	{
		if ( effectDecals.TryGetValue( shader, out var cached ) )
			return cached;
		var plan = DescribeMaterial( shader );
		if ( plan.Stage is not { } stage || (stage.Src != Formats.BlendFactor.OneMinusSrcColor && stage.Dst != Formats.BlendFactor.OneMinusSrcColor) )
			return LoadTexture( plan.TexturePath ?? shader );
		var imagePath = ResolveImage( plan.TexturePath ?? shader );
		if ( imagePath == null )
			return null;
		using var bitmap = Bitmap.CreateFromBytes( ReadFile( imagePath ) );
		var pixels = bitmap.GetPixels();
		for ( int i = 0; i < pixels.Length; i++ )
		{
			var color = pixels[i];
			pixels[i] = Color.Black.WithAlpha( Math.Max( color.r, Math.Max( color.g, color.b ) ) * color.a );
		}
		bitmap.SetPixels( pixels );
		return effectDecals[shader] = bitmap.ToTexture();
	}
}
