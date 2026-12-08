using System;

namespace Doom;

/// <summary>
/// Materials and texture sizes, resolved through the map's WAD stack so a PWAD's replacements win.
/// Missing names fall back to the default material, as a missing texture is drawn as garbage in vanilla.
/// </summary>
partial class MapLoader
{
	private readonly Dictionary<string, Material> _flatMaterials = [];
	private readonly HashSet<int> _translucentTags = [];
	private readonly Dictionary<string, Material> _translucentMaterials = [];
	private readonly Dictionary<string, Material> _wallMaterials = [];
	private readonly Dictionary<string, (float Width, float Height)> _textureSizes = [];
	private Material _skyMaterial;
	private Material _defaultMaterial;

	/// <summary>The sky texture for this map. Default asks the mount, which follows vanilla's episode and map rules.</summary>
	protected virtual string GetSkyTexture() => Wads.Info( Map.Name )?.Sky ?? Host.GetSkyTexture( Map.Name );

	/// <summary>The flat that marks a ceiling (or floor) as open sky.</summary>
	protected virtual bool IsSkyFlat( string name ) => name == "F_SKY1";

	protected Material DefaultMaterial => _defaultMaterial ??= Material.Load( "materials/default.vmat" );

	private void ResetMaterials()
	{
		_flatMaterials.Clear();
		_wallMaterials.Clear();
		_translucentTags.Clear();
		_translucentMaterials.Clear();
		_textureSizes.Clear();
		skyTransfers.Clear();
		transferMaterials.Clear();
		_skyMaterial = null;
	}

	protected virtual Material GetFlatMaterial( string name )
	{
		if ( Wads.FindFlat( name, out _ ) is null )
			return DefaultMaterial;

		return Material.Load( Host.Url( GameMount.FlatPath( Wads.SurfaceOwner( name, false ).Name, name ), "vmat" ) ) ?? DefaultMaterial;
	}

	protected virtual Material GetWallMaterial( string name )
	{
		if ( Wads.FindTexture( name, out _ ) is null )
			return DefaultMaterial;

		return Material.Load( Host.Url( GameMount.TexturePath( Wads.SurfaceOwner( name, true ).Name, name ), "vmat" ) ) ?? DefaultMaterial;
	}

	protected virtual Material GetSkyMaterial()
	{
		var name = GetSkyTexture();
		if ( Wads.FindTexture( name, out _ ) is null )
		{
			name = "SKY1";
			if ( Wads.FindTexture( name, out _ ) is null )
				return DefaultMaterial;
		}

		return Material.Load( Host.Url( GameMount.SkyPath( Wads.SurfaceOwner( name, true ).Name, name ), "vmat" ) ) ?? DefaultMaterial;
	}

	private Material FlatMaterial( string name )
	{
		if ( !_flatMaterials.TryGetValue( name, out var material ) )
			_flatMaterials[name] = material = GetFlatMaterial( name );
		return material;
	}

	private bool TranslucentMiddle( int index )
	{
		var line = _lines[index];
		return (line.Special == 260 && line.Tag == 0) || _translucentTags.Contains( line.Id );
	}

	private Material WallMaterial( string name, bool translucent = false )
	{
		if ( !_wallMaterials.TryGetValue( name, out var material ) )
			_wallMaterials[name] = material = GetWallMaterial( name );
		if ( !translucent || material is null || material.IsError ) return material;
		if ( !_translucentMaterials.TryGetValue( name, out var blended ) )
		{
			blended = material.CreateCopy();
			blended.SetFeature( "F_TRANSLUCENT", 1 );
			_translucentMaterials[name] = blended;
		}
		return blended;
	}

	private readonly Dictionary<ushort, int> skyTransfers = [];
	private readonly Dictionary<int, Material> transferMaterials = [];

	private Material SkyMaterial( int sector )
	{
		if ( skyTransfers.TryGetValue( _sectors[sector].Tag, out int line ) )
		{
			if ( !transferMaterials.TryGetValue( line, out var material ) )
				transferMaterials[line] = material = Material.Load( $"{Path}/sky-{line}.vmat" );
			if ( material is { IsError: false } ) return material;
		}
		return _skyMaterial ??= GetSkyMaterial();
	}

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.Material;
		if ( !name.StartsWith( "sky-", StringComparison.Ordinal ) || !name.EndsWith( ".vmat", StringComparison.Ordinal )
			|| !int.TryParse( name.AsSpan( 4, name.Length - 9 ), out int index ) || (uint)index >= Map.Linedefs.Count ) return null;

		var line = Map.Linedefs[index];
		if ( line.Special is not (271 or 272) || line.RightSidedef >= Map.Sidedefs.Count ) return null;
		var side = Map.Sidedefs[line.RightSidedef];
		var stack = Host.GetWads( WadName );
		if ( stack?.FindTexture( side.Upper, out _ ) is null ) return null;
		var owner = stack.SurfaceOwner( side.Upper, true );
		return new SkyMaterialLoader( Host.Url( GameMount.TexturePath( owner.Name, side.Upper ), "vtex" ),
			new Vector3( line.Special == 271 ? -1 : 1, side.OffsetX / 64f, side.OffsetY ) );
	}

	private (float Width, float Height) TextureSize( string name )
	{
		if ( !_textureSizes.TryGetValue( name, out var size ) )
		{
			var texture = Wads.FindTexture( name, out _ );
			_textureSizes[name] = size = texture is null ? (64, 64) : (texture.Width, texture.Height);
		}

		return size;
	}
}
