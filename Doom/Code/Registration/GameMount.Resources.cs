using System;
using Doom.Wad;

namespace Doom;

partial class GameMount
{
	// Every resource lives in its WAD's folder, so a PWAD's replacement never collides with the IWAD's.
	public static string FlatPath( string wad, string name ) => $"{wad}/flats/{ResourceName( name )}";
	public static string TexturePath( string wad, string name ) => $"{wad}/textures/{ResourceName( name )}";
	public static string SkyPath( string wad, string name ) => $"{wad}/skies/{ResourceName( name )}";
	public static string SpritePath( string wad, string lump ) => $"{wad}/sprites/{ResourceName( lump )}";
	public static string ThingSpritePath( string wad, ThingType type ) => $"{wad}/things/{type.Name}.sprite";
	public static string ThingPrefabPath( string wad, ThingType type ) => $"{wad}/things/{type.Name}.prefab";
	public static string ThingFramePath( string wad, ThingType type, string lump, bool flipped ) => $"{wad}/things/{type.Name}/{ResourceName( lump )}{(flipped ? "_flip" : "")}";
	public static string SoundPath( string wad, string name ) => $"{wad}/sounds/{ResourceName( name )}";
	public static string SoundEventPath( string wad, string name ) => $"{SoundPath( wad, name )}.sound";
	internal static string EndPicturePath( string wad, string name ) => $"{wad}/endings/{ResourceName( name )}";
	public static string MapPath( string wad, string name ) => $"{wad}/maps/{ResourceName( name )}";

	/// <summary>Lump names can hold characters that don't belong in a path (sprites like VILE\0).</summary>
	public static string ResourceName( string name ) => Uri.EscapeDataString( name ).Replace( ".", "%2E" ).ToLowerInvariant();

	/// <summary>The full mount URL for a relative resource path, with the engine's extension for its type.</summary>
	public string Url( string path, string extension = null ) => extension is null ? $"mount://{Ident}/{path}" : $"mount://{Ident}/{path}.{extension}";

	private readonly HashSet<string> skyMaterials = [];

	private void RegisterSky( MountContext context, string wad, string texture )
	{
		var path = SkyPath( wad, texture );
		if ( skyMaterials.Add( path ) )
			context.Add( ResourceType.Material, path, new SkyMaterialLoader( Url( TexturePath( wad, texture ), "vtex" ) ) );
	}

	private void MountWad( MountContext context, WadStack stack )
	{
		var wad = stack.Primary;
		var palette = stack.PaletteSource ?? throw new InvalidDataException( $"{wad.Name} has no PLAYPAL and no base WAD to take it from." );

		Lazy<Texture> lightTable = stack.FindLump( "COLORMAP" ) is { Size: >= 32 * 256 } mapColors
			? new( () => SurfaceMaterialLoader.CreateLightTable( palette.Value, mapColors ) ) : null;

		foreach ( var flat in stack.Entries( layer => layer.Flats, flat => flat.Name ) )
		{
			if ( stack.SurfaceOwner( flat.Name, false ) != wad ) continue;
			var cycle = stack.GetAnimation( false, flat.Name );
			var frames = cycle is null
				? [() => flat.Picture]
				: cycle.Frames.Select( name => (Func<Picture>)(() => stack.FindFlat( name, out _ )?.Picture) ).ToArray();

			AddSurface( context, FlatPath( wad.Name, flat.Name ), palette, frames, cycle?.Tics ?? 0, lightTable );
		}

		foreach ( var texture in stack.Entries( layer => layer.Textures, texture => texture.Name ) )
		{
			if ( stack.SurfaceOwner( texture.Name, true ) != wad ) continue;
			var cycle = stack.GetAnimation( true, texture.Name );
			var frames = cycle is null
				? [() => texture.Compose( stack.FindPatch )]
				: cycle.Frames.Select( name => (Func<Picture>)(() => stack.FindTexture( name, out _ )?.Compose( stack.FindPatch )) ).ToArray();

			AddSurface( context, TexturePath( wad.Name, texture.Name ), palette, frames, cycle?.Tics ?? 0, lightTable );

			if ( texture.Name.StartsWith( "SKY", StringComparison.Ordinal ) )
				RegisterSky( context, wad.Name, texture.Name );
		}

		foreach ( var sprite in wad.Sprites.Unique )
			context.Add( ResourceType.Texture, SpritePath( wad.Name, sprite.Name ), new PictureTextureLoader( palette, [() => sprite.Picture], array: false ) );

		foreach ( var sound in wad.Sounds.Unique )
		{
			var path = SoundPath( wad.Name, sound.Name );
			var loader = new SoundLoader( sound );
			context.Add( ResourceType.Sound, path, loader );
			context.Add( ResourceType.GameResource, $"{path}.sound", new SoundEventLoader( loader.Path ) );
		}

		foreach ( var name in stack.EndPictures )
		{
			if ( stack.FindPatch( name ) is not { } patch ) continue;
			context.Add( ResourceType.Texture, EndPicturePath( wad.Name, name ),
				new PictureTextureLoader( palette, [() => patch.Picture], array: false ) );
		}

		foreach ( var name in stack.Backdrops )
		{
			Func<Picture> image;
			if ( stack.FindFlat( name, out _ ) is { } flat ) image = () => flat.Picture;
			else if ( stack.FindPatch( name ) is { } patch ) image = () => patch.Picture;
			else continue;
			context.Add( ResourceType.Texture, $"{wad.Name}/backdrops/{ResourceName( name )}", new PictureTextureLoader( palette, [image], array: false ) );
		}

		if ( stack.InvulnerabilityMap is { } colormap )
			context.Add( ResourceType.Texture, InvulnerabilityTexture.AssetPath( wad.Name ), new InvulnerabilityTexture( palette, colormap ) );

		RegisterMusic( context, stack );
		AmmoPools.Register( context, stack.Ammo.Where( pool => pool.Directory != "ammo" ) );
		RegisterThings( context, stack, palette );

		foreach ( var map in stack.Entries( layer => layer.Maps, map => map.Name ) )
		{
			if ( stack.Info( map.Name )?.Sky is { } sky && stack.FindTexture( sky, out _ ) is not null )
				RegisterSky( context, stack.SurfaceOwner( sky, true ).Name, sky );

			context.Add( ResourceType.Scene, MapPath( wad.Name, map.Name ), new MapLoader( wad.Name, map ) );
		}
	}

	private void AddSurface( MountContext context, string path, Lazy<Palette> palette, Func<Picture>[] frames, int tics, Lazy<Texture> lightTable )
	{
		var texture = new PictureTextureLoader( palette, frames, array: true );
		context.Add( ResourceType.Texture, path, texture );
		context.Add( ResourceType.Material, path, new SurfaceMaterialLoader( texture, tics, lightTable ) );
	}

}
