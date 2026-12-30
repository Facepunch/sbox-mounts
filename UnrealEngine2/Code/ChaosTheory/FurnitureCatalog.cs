using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnrealEngine2.Formats;

namespace UnrealEngine2.ChaosTheory;

internal sealed record FurnitureTexture( string Name, int PackageOffset, UnrealTexture Image );

internal sealed class FurnitureCatalog
{
	internal List<FurnitureMesh> Meshes { get; } = new();
	internal Dictionary<string, FurnitureTexture> Surfaces { get; } = new();

	internal static bool ValidPath( string path ) => path.Length is > 0 and <= 180 &&
		path.All( c => char.IsAsciiLetterOrDigit( c ) || c is '_' or '-' or '/' ) &&
		!path.StartsWith( '/' ) && !path.Contains( "//" );

	internal FurnitureCatalog( Stream file )
	{
		var entries = UmdArchive.Read( file );
		foreach ( var (path, entry) in entries )
		{
			if ( !path.EndsWith( ".usx" ) ) continue;
			using var source = entry.Open( file );
			var package = new UnrealPackage( source, PackageFormat.ChaosTheory );
			foreach ( var export in package.Exports )
			{
				if ( package.ClassName( export ) != "StaticMesh" ) continue;
				var mesh = FurnitureMesh.Parse( source, entry, package, export );
				if ( mesh is not null ) Meshes.Add( mesh );
			}
		}

		// Only open texture packages referenced by furniture. Resolve all
		// sections before registering any resources for a model.
		var names = Meshes.SelectMany( m => m.Sections ).Select( s => s.Surface ).Distinct();
		foreach ( var group in names.GroupBy( name => name.Split( '/' )[0] ) )
		{
			if ( !entries.TryGetValue( group.Key + ".utx", out var entry ) ) continue;
			ReadSurfaces( file, entry, group.ToHashSet() );
		}

		Meshes.RemoveAll( mesh => mesh.Sections.Any( s => !Surfaces.ContainsKey( s.Surface ) ) );
	}

	void ReadSurfaces( Stream file, UmdArchive.Entry entry, HashSet<string> names )
	{
		using var stream = entry.Open( file );
		var package = new UnrealPackage( stream, PackageFormat.ChaosTheory );
		var loaded = new Dictionary<int, FurnitureTexture>();
		foreach ( var export in package.Exports )
		{
			if ( package.ClassName( export ) != "SCX_basic_material" ) continue;
			string surface = package.ObjectPath( export.Object, entry.Name ).ToLowerInvariant();
			if ( !names.Contains( surface ) || !ValidPath( surface ) ) continue;

			using var reader = new ExportReader( stream, package, export );
			int index = 0;
			while ( reader.ReadTag( out var tag ) )
			{
				if ( tag.Name == "Base" && tag.Type == 5 ) index = reader.ReadIndex();
				stream.Position = tag.End;
			}

			if ( index <= 0 || index > package.Exports.Length || package.ClassName( index ) != "Texture" ) continue;
			if ( !loaded.TryGetValue( index, out var image ) )
			{
				var texture = package.Exports[index - 1];
				string name = package.ObjectPath( texture.Object, entry.Name ).ToLowerInvariant();
				// A few shipped exports point to the editor's grey placeholder.
				if ( name.Contains( "placeholder" ) || !ValidPath( name ) || !IsOpaque( stream, package, texture ) ) continue;
				var data = UnrealTexture.Read( stream, package, texture, headerOnly: true );
				if ( data.Format is not (TextureFormat.Dxt1 or TextureFormat.Dxt3 or TextureFormat.Dxt5) ) continue;
				image = new FurnitureTexture( name, entry.Offset, data );
				loaded.Add( index, image );
			}

			Surfaces.Add( surface, image );
		}
	}

	static bool IsOpaque( Stream stream, UnrealPackage package, UnrealPackage.Export texture )
	{
		using var reader = new ExportReader( stream, package, texture );
		while ( reader.ReadTag( out var tag ) )
		{
			if ( tag.Name is "bAlphaTexture" or "bMasked" && tag.BoolValue ) return false;
			if ( tag.Name == "AnimNext" ) return false;
			stream.Position = tag.End;
		}

		return true;
	}
}
