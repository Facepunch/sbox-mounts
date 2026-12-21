using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.IO;

namespace UnrealEngine2.Postal2.Npcs;

partial class PawnCatalog
{
	internal sealed class Chameleon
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

		public AppearanceSet Choices( Defaults pawn )
		{
			if ( pawn.IntegratedHead || pawn.HeadChoices is null ) return null;
			var bodies = new List<AppearancePart>();
			var heads = new List<AppearancePart>();
			var body = pawn.Skins is { Length: > 0 } ? pawn.Skins[0] : null;
			if ( body is not null && !IsPlaceholder( body ) && pawn.Model is not null )
				bodies.Add( new( body, pawn.Model ) );
			else
				Add( bodies, pawn.BodyChoices, pawn.BodyPackages );
			if ( pawn.HeadSkin is not null )
			{
				var model = pawn.Head ?? FindMesh( pawn.HeadPackages, pawn.HeadSkin );
				if ( model is not null ) heads.Add( new( pawn.HeadSkin, model ) );
			}
			else Add( heads, pawn.HeadChoices, pawn.HeadPackages );
			if ( heads.Count == 0 ) return null;
			var set = new AppearanceSet( bodies.ToArray(), heads.ToArray(), pawn.HeadSkin is not null, pawn.RequestedGender, pawn.OnlyGender );
			return set.Bodies.Length > 0 ? set : null;

			void Add( List<AppearancePart> parts, string[] choices, string[] packages )
			{
				if ( choices is null ) return;
				foreach ( var choice in choices )
				{
					if ( choice.Equals( "end", StringComparison.OrdinalIgnoreCase ) ) break;
					if ( FindSkin( choice ) is { } skin && FindMesh( packages, skin ) is { } mesh )
						parts.Add( new( skin, mesh ) );
				}
			}
		}

		internal static bool IsPlaceholder( string path ) => path is not null && Path.GetFileName( path ).StartsWith( "XX__", StringComparison.OrdinalIgnoreCase );

		string FindSkin( string name )
		{
			if ( skins.TryGetValue( name, out var path ) ) return path;
			path = $"materials/{name.Replace( '.', '/' )}.vmat";
			return mount.GetByPath( $"mount://{mount.Ident}/{path}" ) is null ? null : path;
		}

		internal string FindMesh( string[] packages, string skin )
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
