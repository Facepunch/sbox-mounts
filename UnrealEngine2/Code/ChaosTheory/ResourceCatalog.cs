using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnrealEngine2.Formats;

namespace UnrealEngine2.ChaosTheory;

internal sealed record MapTexture( string Name, int PackageOffset, UnrealTexture Image, bool Masked );
internal sealed record MapMaterial( MapTexture Texture, string Kind, bool Cutout, byte Alpha )
{
	internal bool Transparent => Kind is "SCX_glass_material" or "SCX_reflection_material" || Alpha < 255;
	internal bool Unlit => Kind is "SCX_glow_material" or "SCX_unlit_material";
}

internal sealed class ResourceCatalog
{
	internal Dictionary<string, StaticMesh> Models { get; } = new();
	internal Dictionary<string, MapMaterial> Surfaces { get; } = new();

	// Expose complete, self-contained prop meshes separately from the maps.
	// Collision proxies and effects remain internal to the scene loader.
	internal IEnumerable<StaticMesh> Props => Models.Values.Where( IsProp );

	bool IsProp( StaticMesh mesh )
	{
		string group = mesh.Name.Split( '/' ).ElementAtOrDefault( 1 );
		bool common = group is "furniture" or "furnitures" or "electronics" or "industrial" or "kitchen" or "vehicles" or "vehicules";
		if ( !common )
		{
			if ( group is not ("objects" or "interactive_objects" or "details" or "janitor_details" or "office" or "livingroom" or
				"bathroom" or "bathrooms" or "electronic" or "light" or "lights" or "light_fixtures" or "lightfixtures" or
				"medikit" or "throwable" or "equipment_npc" or "equipment_sam" or "weapons_sam" or "guns" or
				"signs" or "door" or "doors" or "trash") ) return false;

			// Keep flat decals, effect sheets and large level chunks out of the prop list.
			var size = mesh.Bounds.Size;
			if ( MathF.Min( size.x, MathF.Min( size.y, size.z ) ) < 0.5f || size.Length > 1600 ||
				mesh.Name.Contains( "spark" ) || mesh.Name.Contains( "dummy" ) || mesh.Name.Contains( "_temp_" ) ) return false;
		}
		if ( mesh.Name.EndsWith( "_col" ) || mesh.Name.Contains( "placeholder" ) || mesh.Name.Contains( "/cable_" ) ) return false;

		bool visible = false;
		foreach ( var section in mesh.Sections )
		{
			if ( section.Surface is null || !Surfaces.TryGetValue( section.Surface, out var material ) ||
				material.Kind != "SCX_basic_material" || material.Transparent || material.Texture is not { Masked: false } image ||
				image.Name.Contains( "placeholder" ) || image.Name.Contains( "/default_" ) || image.Name.EndsWith( "/skytemp" ) ) return false;
			// A mirror can have a transparent plane and a visible frame.
			// The separate repair plane has no visible sections of its own.
			if ( !common && (material.Cutout || image.Name.Contains( "transparent100" )) ) return false;
			if ( !image.Name.Contains( "transparent100" ) ) visible = true;
		}
		return visible;
	}

	// Imports can have identical object paths but different material classes.
	// Keep the original basic material path for the asset browser.
	static string Key( string path, string kind )
	{
		var name = Normalize( path );
		if ( kind == "SCX_basic_material" )
		{
			// Two GCS imports include the class suffix only in the level.
			if ( name.StartsWith( "04_gcs_tex/structure_int/brickarch" ) && name.EndsWith( "_scbm" ) ) return name[..^5];
			return name;
		}
		return name + "_" + Normalize( kind );
	}

	internal static string MaterialKey( UnrealPackage package, int id, string name ) =>
		id == 0 ? null : Key( package.ObjectPath( id, name ), package.ClassName( id ) );

	internal static string Normalize( string path )
	{
		if ( path.Length is 0 or > 200 || path.StartsWith( '/' ) || path.Contains( "//" ) )
			throw new InvalidDataException( "Invalid object path." );
		var chars = path.ToLowerInvariant().ToCharArray();
		for ( int i = 0; i < chars.Length; i++ )
			if ( !char.IsAsciiLetterOrDigit( chars[i] ) && chars[i] is not ('_' or '-' or '/') ) chars[i] = '_';
		return new string( chars );
	}

	sealed record Surface( string Kind, List<(int Order, string Key)> References, bool Cutout, byte Alpha );

	internal ResourceCatalog( Stream file )
	{
		var entries = UmdArchive.Read( file );
		var links = new Dictionary<string, Surface>();
		foreach ( var (path, entry) in entries )
		{
			using var source = entry.Open( file );
			var package = new UnrealPackage( source, PackageFormat.ChaosTheory );
			foreach ( var export in package.Exports )
			{
				var kind = package.ClassName( export );
				if ( kind == "StaticMesh" )
				{
					var mesh = StaticMesh.Parse( source, entry, package, export );
					if ( mesh is not null ) Models.Add( mesh.Name, mesh );
					continue;
				}

				if ( !path.EndsWith( ".utx" ) ) continue;
				if ( kind == "Texture" )
				{
					var image = ReadTexture( source, package, entry, export );
					if ( image is not null ) Surfaces.Add( Key( package.ObjectPath( export.Object, entry.Name ), kind ), new( image, kind, image.Masked, 255 ) );
				}
				else if ( kind.StartsWith( "SCX_" ) || kind is "Shader" or "Combiner" or "FinalBlend" or "TexPanner" or "TexScaler" )
				{
					string name = Key( package.ObjectPath( export.Object, entry.Name ), kind );
					links.Add( name, ReadSurface( source, package, entry.Name, export, kind ) );
				}
			}
		}

		// Resolve after indexing all packages. State selectors and layered
		// materials can refer to a texture via another package or selector.
		foreach ( var key in links.Keys ) Resolve( key, 0 );

		MapMaterial Resolve( string key, int depth )
		{
			if ( Surfaces.TryGetValue( key, out var existing ) ) return existing;
			if ( depth >= 8 || !links.TryGetValue( key, out var link ) ) return null;
			MapMaterial fallback = null;
			foreach ( var reference in link.References.OrderBy( r => r.Order ) )
			{
				var source = Resolve( reference.Key, depth + 1 );
				if ( source?.Texture is null )
				{
					fallback ??= source;
					continue;
				}
				if ( link.Kind is "SCX_state_material" or "SCX_combine_material" ) return Surfaces[key] = source;
				return Surfaces[key] = new( source.Texture, link.Kind, link.Cutout || source.Cutout, link.Alpha );
			}

			// A number of reflection and glass effects have no diffuse image.
			return Surfaces[key] = fallback ?? new( null, link.Kind, false, link.Alpha );
		}
	}

	static MapTexture ReadTexture( Stream stream, UnrealPackage package, UmdArchive.Entry entry, UnrealPackage.Export export )
	{
		using var reader = new ExportReader( stream, package, export );
		bool masked = false;
		while ( reader.ReadTag( out var tag ) )
		{
			if ( tag.Name is "bMasked" or "bAlphaTexture" && tag.BoolValue ) masked = true;
			if ( tag.Name == "Format" && (TextureFormat)reader.ReadByte() is not
				(TextureFormat.Dxt1 or TextureFormat.Dxt3 or TextureFormat.Dxt5 or TextureFormat.Rgba8 or TextureFormat.P8) ) return null;
			stream.Position = tag.End;
		}

		string name = Normalize( package.ObjectPath( export.Object, entry.Name ) );
		var data = UnrealTexture.Read( stream, package, export, headerOnly: true );
		return new( name, entry.Offset, data, masked );
	}

	static Surface ReadSurface( Stream stream, UnrealPackage package, string name, UnrealPackage.Export export, string kind )
	{
		using var reader = new ExportReader( stream, package, export );
		var links = new List<(int, string)>();
		byte alpha = 255;
		bool cutout = false;
		while ( reader.ReadTag( out var tag ) )
		{
			if ( tag.Type == 1 && tag.Name == "Alpha" ) alpha = reader.ReadByte();
			if ( tag.Type == 1 && tag.Name == "PunchThroughLevel" ) cutout = reader.ReadByte() != 0;
			if ( tag.Type == 5 )
			{
				int priority = tag.Name switch
				{
					"Base" or "Default" or "Diffuse" => 0,
					"Materials" or "Material" or "Material1" => 1,
					"SelfIllumination" or "Glow" => 2,
					"Specular" or "Off" => 3,
					_ => -1
				};
				int id = reader.ReadIndex();
				if ( priority >= 0 && id != 0 ) links.Add( (priority, MaterialKey( package, id, name )) );
			}
			stream.Position = tag.End;
		}
		return new( kind, links, cutout, alpha );
	}
}
