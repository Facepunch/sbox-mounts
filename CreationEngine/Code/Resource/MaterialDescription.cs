using Sandbox.Utility;

namespace CreationEngine;

/// <summary>
/// A texture, and a name that only it has among those of a mount's materials.
/// </summary>
sealed class MaterialTexture( string name, Func<Texture> create )
{
	public static readonly MaterialTexture White = new( "white", () => Texture.White );

	public static readonly MaterialTexture FlatNormal = new( "flat normal", () => Texture.Create( 1, 1 ).WithData( new byte[] { 128, 128, 255, 0 } ).Finish() );

	Texture texture;

	public string Name => name;

	/// <summary>It's only created once it's asked for.</summary>
	public Texture Texture => texture ??= create();

	public bool IsCubemap => Texture is { Depth: CubeFaces };

	const int CubeFaces = 6;
}

/// <summary>
/// Everything that a material is given, by which those that are the same are told. Whatever sets it up should always do
/// so in the same order, and leave out what makes no difference.
/// </summary>
sealed class MaterialDescription
{
	enum Kind : byte { Feature, Value, Texture, LightProbe }

	readonly string shader;
	readonly MemoryStream contents = new();
	readonly BinaryWriter writer;
	readonly List<Action<Material>> steps = [];

	public MaterialDescription( string shader )
	{
		this.shader = shader;
		writer = new BinaryWriter( contents );
		writer.Write( shader );
	}

	/// <summary>The same for all that describe the same material.</summary>
	public ulong Hash
	{
		get
		{
			writer.Flush();
			return Crc64.FromBytes( contents.ToArray() );
		}
	}

	void Add( Kind kind, string name, Action<Material> step )
	{
		writer.Write( (byte)kind );
		writer.Write( name );
		steps.Add( step );
	}

	public void SetFeature( string name, int value )
	{
		Add( Kind.Feature, name, x => x.SetFeature( name, value ) );
		writer.Write( value );
	}

	public void Set( string name, bool value ) => Set( name, value ? 1f : 0f );
	public void Set( string name, float value ) => Set( name, new Vector4( value, 0, 0, 0 ) );
	public void Set( string name, Vector3 value ) => Set( name, new Vector4( value, 0 ) );

	public void Set( string name, Vector4 value )
	{
		Add( Kind.Value, name, x => x.Set( name, value ) );
		Write( value.x );
		Write( value.y );
		Write( value.z );
		Write( value.w );

		// Negative zero is no different.
		void Write( float component ) => writer.Write( component == 0 ? 0f : component );
	}

	public void Set( string name, MaterialTexture texture )
	{
		Add( Kind.Texture, name, x => x.Set( name, texture.Texture ) );
		writer.Write( texture.Name );
	}

	/// <summary>Shaders ask for this themselves, but materials made at runtime don't pick that up.</summary>
	public void UseLightProbe() => Add( Kind.LightProbe, "", x => x.Attributes.Set( "NeedsLightProbe", true ) );

	public Material Create( string name )
	{
		var material = Material.Create( name, shader );
		foreach ( var step in steps )
			step( material );
		return material;
	}
}

/// <summary>
/// Has models share the materials that are the same, for them to be drawn together. Each NIF comes with its own.
/// </summary>
/// <param name="name">What the names of materials start with.</param>
sealed class MaterialCache( string name )
{
	// Meshes only hold on to the native side of their materials.
	readonly Dictionary<ulong, Material> materials = [];
	readonly Dictionary<ulong, WeakReference<Material>> passing = [];

	/// <summary>The material that's as described. It's shared, so it shouldn't be changed.</summary>
	public Material Get( MaterialDescription description )
	{
		ulong hash = description.Hash;
		if ( !materials.TryGetValue( hash, out var material ) || !material.IsValid() )
			materials[hash] = material = description.Create( $"{name}/materials/{hash:x16}" );
		return material;
	}

	/// <summary>
	/// Like <see cref="Get"/>, but it's let go of along with whatever asked for it, which has to hold on to it for as long
	/// as it's drawn. It's for what comes and goes, and has too many materials to keep.
	/// </summary>
	public Material GetPassing( MaterialDescription description )
	{
		ulong hash = description.Hash;
		if ( passing.TryGetValue( hash, out var weak ) && weak.TryGetTarget( out var found ) && found.IsValid() )
			return found;

		var material = description.Create( $"{name}/materials/{hash:x16}" );
		passing[hash] = new WeakReference<Material>( material );
		return material;
	}

	public void Clear()
	{
		materials.Clear();
		passing.Clear();
	}
}
