using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.IO;

namespace UnrealEngine2.Postal2.Npcs;

partial class PawnCatalog
{
	sealed class Chameleon
	{
		readonly GameMount mount;
		readonly Dictionary<string, string> skins = new( StringComparer.OrdinalIgnoreCase );

		public Chameleon( GameMount mount )
		{
			this.mount = mount;
			var prefix = $"mount://{mount.Ident}/materials/";
			foreach ( var item in mount.GetAll( ResourceType.Material ) )
			{
				var path = item.Path;
				if ( !path.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) || !path.Contains( "__" ) ) continue;
				var relative = path[prefix.Length..];
				var packageEnd = relative.IndexOf( '/' );
				if ( packageEnd > 0 )
					skins.TryAdd( $"{relative[..packageEnd]}.{Path.GetFileNameWithoutExtension( relative )}", $"materials/{relative}" );
			}
		}

		public Defaults Resolve( Defaults pawn )
		{
			if ( pawn.HeadChoices is null ) return null;
			var body = pawn.Skins is { Length: > 0 } ? pawn.Skins[0] : null;
			var result = Match( body, pawn.Model );
			if ( result is not null || pawn.BodyChoices is null ) return result;
			foreach ( var choice in pawn.BodyChoices )
			{
				if ( choice.Equals( "end", StringComparison.OrdinalIgnoreCase ) ) break;
				body = FindSkin( choice );
				if ( body is null ) continue;
				var model = FindMesh( pawn.BodyPackages, body );
				if ( model is not null && Match( body, model ) is { } appearance ) return appearance;
			}
			return null;

			Defaults Match( string skin, string model )
			{
				if ( skin is null || model is null ) return null;
				if ( pawn.HeadSkin is not null )
				{
					if ( Path.GetFileName( skin ).StartsWith( "XX__", StringComparison.OrdinalIgnoreCase ) ) return null;
					var fixedHead = pawn.Head ?? FindMesh( pawn.HeadPackages, pawn.HeadSkin );
					return fixedHead is null ? null : pawn with { Model = model, Skins = [skin], Head = fixedHead };
				}
				var name = Path.GetFileNameWithoutExtension( skin );
				var mesh = MeshName( name );
				// A fixed uniform can specify its head choices directly, without a Chameleon body code.
				if ( mesh is null && pawn.BodyChoices is { Length: > 0 } ) return null;
				var bodyType = mesh?.StartsWith( "Fat", StringComparison.OrdinalIgnoreCase ) == true ? 'F' : 'A';
				var prefix = mesh is null ? "" : $"{name[..2]}{bodyType}__";
				foreach ( var choice in pawn.HeadChoices )
				{
					if ( choice.Equals( "end", StringComparison.OrdinalIgnoreCase ) ) break;
					var headSkin = FindSkin( choice );
					if ( headSkin is null || !Path.GetFileName( headSkin ).StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) ) continue;
					if ( FindMesh( pawn.HeadPackages, headSkin ) is { } head )
						return pawn with { Model = model, Skins = [skin], Head = head, HeadSkin = headSkin };
				}
				return null;
			}
		}

		string FindSkin( string name )
		{
			if ( skins.TryGetValue( name, out var path ) ) return path;
			path = $"materials/{name.Replace( '.', '/' )}.vmat";
			return mount.GetByPath( $"mount://{mount.Ident}/{path}" ) is null ? null : path;
		}

		string FindMesh( string[] packages, string skin )
		{
			var name = MeshName( Path.GetFileNameWithoutExtension( skin ) );
			if ( name is null || packages is null ) return null;
			foreach ( var package in packages )
			{
				var path = $"models/{package}/{name}.vmdl";
				if ( mount.GetByPath( $"mount://{mount.Ident}/{path}" ) is not null ) return path;
			}
			return null;
		}

		static string MeshName( string name )
		{
			var start = name.LastIndexOf( "__", StringComparison.Ordinal );
			return start < 0 ? null : name[(start + 2)..];
		}
	}
}
