using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Sandbox;
using Prey.Formats;

namespace Prey.Maps;

/// <summary>What places on the station look like all around, which is what's seen in everything shiny there and lights what no lamp reaches.</summary>
internal sealed class StationProbes( PreyGameMount host )
{
	readonly ConcurrentDictionary<string, Lazy<CubeFile>> read = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Texture> made = new( StringComparer.OrdinalIgnoreCase );

	static string PathOf( string name ) => name.Substring( 0, name.LastIndexOf( '.' ) ) + ".dds";

	/// <summary>Any thread.</summary>
	public CubeFile Prepare( string name, int size ) => read.GetOrAdd( name, x => new Lazy<CubeFile>( () => CubeFile.Read( host.Files.Read, PathOf( x ), size ) ) ).Value;

	/// <summary>Main thread only. Null if it isn't there.</summary>
	public Texture Get( string name, int size )
	{
		if ( made.TryGetValue( name, out var known ) && (known is null || known.IsValid()) )
			return known;
		return made[name] = Prepare( name, size ) is { } cube ? Create( $"{PreyGameMount.Id}/{name}", cube.Size, ImageFormat.BC6H, cube.Faces ) : null;
	}

	/// <summary>The smallest come first, and each has its six sides one after another.</summary>
	internal static Texture Create( string name, int size, ImageFormat format, byte[][][] faces )
	{
		int total = 0;
		foreach ( var mip in faces )
			foreach ( var face in mip )
				total += face.Length;
		var data = new byte[total];
		int at = 0;
		for ( int i = faces.Length - 1; i >= 0; i-- )
		{
			foreach ( var face in faces[i] )
			{
				face.AsSpan().CopyTo( data.AsSpan( at ) );
				at += face.Length;
			}
		}
		return Texture.CreateCube( size, size, format ).WithName( name ).WithMips( faces.Length ).WithData( data ).WithStaticUsage().Finish();
	}

	Texture earthshine;

	/// <summary>What reaches the outside of the station besides the sun: most of it from the Earth below, and some from its own lights.</summary>
	public Texture Earthshine()
	{
		if ( earthshine.IsValid() )
			return earthshine;
		var faces = new List<byte[][]>();
		for ( int size = 32; size >= 1; size /= 2 )
		{
			var sides = new byte[6][];
			for ( int f = 0; f < 6; f++ )
			{
				var side = sides[f] = new byte[size * size * 4];
				for ( int i = 0; i < size * size; i++ )
				{
					float x = (i % size + 0.5f) / size * 2 - 1, y = (i / size + 0.5f) / size * 2 - 1;
					var way = (f switch { 0 => new Vector3( 1, -x, -y ), 1 => new Vector3( -1, x, -y ), 2 => new Vector3( x, 1, -y ), 3 => new Vector3( -x, -1, -y ), 4 => new Vector3( x, -y, 1 ), _ => new Vector3( x, y, -1 ) }).Normal;
					float below = Math.Clamp( 0.5f - way.z * 0.75f, 0, 1 );
					below *= below;
					(side[i * 4], side[i * 4 + 1], side[i * 4 + 2], side[i * 4 + 3]) = ((byte)(26 + 74 * below), (byte)(29 + 100 * below), (byte)(36 + 134 * below), 255);
				}
			}
			faces.Add( sides );
		}
		return earthshine = Create( $"{PreyGameMount.Id}/earthshine", 32, ImageFormat.RGBA8888, faces.ToArray() );
	}
}
