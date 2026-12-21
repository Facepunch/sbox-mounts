using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.IO;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Base;

public abstract partial class GameMount
{
	sealed class PlacedMaterial : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			var result = Material.Create( Path, "shaders/ue2/vertexlit_world.shader" );
			result.Set( "g_tColor", Texture.Load( Parent.Path ) );
			return result;
		}
	}

	sealed class PlacedLightmap( string file, UnrealPackage package ) : ResourceLoader<GameMount>
	{
		// One texel per source vertex. All placements of a mesh share its original render buffers.
		const int Width = 1024;
		public Dictionary<int, int> Offsets { get; } = [];

		protected override object Load()
		{
			using var stream = Host.files.OpenRead( file );
			var blocks = new List<(long Start, int Count)>();
			int total = 0;
			Offsets.Clear();
			for ( int i = 0; i < package.Exports.Length; i++ )
			{
				var export = package.Exports[i];
				if ( package.ClassName( export ) != "StaticMeshInstance" || export.Size == 0 ) continue;
				using var reader = new ExportReader( stream, package, export );
				while ( reader.ReadTag( out var tag ) ) stream.Position = tag.End;
				int count = reader.ReadIndex();
				if ( count < 0 || (long)count * 4 > reader.End - stream.Position ) throw new InvalidDataException( "Invalid placed mesh lighting stream." );
				if ( count == 0 ) continue;
				Offsets.Add( i + 1, total );
				blocks.Add( (stream.Position, count) );
				total = checked(total + count);
			}
			int height = Math.Max( 1, (total + Width - 1) / Width );
			var colors = new byte[checked(Width * height * 4)];
			int offset = 0;
			foreach ( var block in blocks )
			{
				stream.Position = block.Start;
				int bytes = block.Count * 4;
				stream.ReadExactly( colors.AsSpan( offset, bytes ) );
				offset += bytes;
			}
			return Texture.Create( Width, height, ImageFormat.RGBA8888 ).WithName( Path ).WithData( colors ).WithStaticUsage().Finish();
		}
	}

	sealed partial class LevelScene
	{
		void ApplyLighting( GameObject obj, PlacedLightmap map, UnrealPlacedActor placed, Stream stream, Dictionary<int, Vector3> ambient )
		{
			var renderer = obj.GetComponent<ModelRenderer>();
			PlacedLighting lighting = null;
			for ( int i = 0; i < renderer.Materials.Count; i++ )
			{
				var material = renderer.Materials.GetOverride( i ) ?? renderer.Model.Materials[i];
				if ( material.ShaderName != WhiteSurface.ShaderName || material.GetFeature( "F_TRANSLUCENT" ) != 0 || material.GetFeature( "F_RENDER_BACKFACES" ) != 0 ) continue;
				var texture = material.GetTexture( "g_tColor" );
				if ( texture?.ResourcePath is not { } path ) continue;
				var replacement = $"{path}/vertexlit.vmat";
				if ( Host.GetByPath( replacement ) is null ) continue;
				if ( lighting is null )
				{
					var atlas = Texture.Load( map.Path );
					if ( atlas is not { IsError: false } || !map.Offsets.TryGetValue( placed.StaticMeshInstance, out int offset ) ) return;
					lighting = obj.AddComponent<PlacedLighting>( false );
					lighting.Atlas = atlas;
					lighting.Offset = offset;
					if ( placed.ZoneActor > 0 && !ambient.ContainsKey( placed.ZoneActor ) )
					{
						var zone = new UnrealZone( stream, package, package.Exports[placed.ZoneActor - 1] );
						ambient.Add( placed.ZoneActor, new Vector3( zone.Ambient.r, zone.Ambient.g, zone.Ambient.b ) * 0.5f );
					}
					lighting.ZoneAmbient = ambient.GetValueOrDefault( placed.ZoneActor );
					lighting.Enabled = true;
				}
				renderer.Materials.SetOverride( i, Material.Load( replacement ) );
			}
		}
	}
}
