using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;
using System.Linq;
using DrawCall = Sandbox.Mounting.CompiledModel.DrawCall;
using KV = System.Collections.Generic.Dictionary<string, object>;
using static SourceEngine2.Formats.VertexBlock;

namespace SourceEngine2.Formats;

/// <summary>The lightmap coordinates of a world mesh's draws.</summary>
sealed class LightmapStreams
{
	public byte[] File { get; }
	readonly KV control;
	readonly Dictionary<DrawCall, (int Buffer, int Offset)> draws = [];
	readonly Dictionary<int, Vector2[]> streams = [];

	public LightmapStreams( byte[] file, CompiledModel model )
	{
		File = file;
		var resource = CompiledResource.Read( file );
		control = resource.ReadData( "CTRL" );
		if ( control.Items( "embedded_meshes" ) is not [KV mesh] ) return;
		var buffers = mesh.Items( "m_vertexBuffers" ).OfType<KV>().ToArray();
		var source = resource.ReadData( "MDAT" ).Items( "m_sceneObjects" ).OfType<KV>().SelectMany( x => x.Items( "m_drawCalls" ).OfType<KV>() ).ToArray();
		if ( source.Length != model.Draws.Count ) return;

		// The engine gives a draw with several streams one buffer. Where the compiler stored a repeated prop once,
		// that buffer also numbers each copy's vertices apart, in draw order.
		var shared = source.GroupBy( x => (Key( x ), Geometry( x )) ).Where( x => x.Count() > 1 ).Select( x => x.Key.Item1 ).ToHashSet();
		var counts = new Dictionary<string, int>();
		for ( int i = 0; i < source.Length; i++ )
		{
			var draw = model.Draws[i];
			var key = Key( source[i] );
			int renumbered = 0;
			if ( shared.Contains( key ) )
			{
				counts.TryGetValue( key, out var first );
				int end = first;
				for ( int k = 0; k < draw.IndexCount; k++ ) end = System.Math.Max( end, draw.GetIndex( k ) + 1 );
				counts[key] = end;
				renumbered = Number( source[i], "m_nBaseVertex" ) - first;
			}
			foreach ( var binding in source[i].Items( "m_vertexBuffers" ).OfType<KV>() )
			{
				int buffer = Number( binding, "m_hBuffer" );
				if ( buffer >= buffers.Length || !buffers[buffer].Items( "m_inputLayoutFields" ).OfType<KV>().Any( IsLightmap ) ) continue;
				draws[draw] = (buffer, renumbered + Number( binding, "m_nBindOffsetBytes" ) / Number( buffers[buffer], "m_nElementSizeInBytes" ));
			}
		}
	}

	static string Key( KV draw ) => string.Join( ";", draw.Items( "m_vertexBuffers" ).OfType<KV>().Select( x => Number( x, "m_hBuffer" ) ) );

	static (int, int, int, int, string) Geometry( KV draw )
	{
		var index = draw.GetValueOrDefault( "m_indexBuffer" ) as KV;
		var first = draw.Items( "m_vertexBuffers" ).OfType<KV>().First();
		return (Number( draw, "m_nBaseVertex" ), Number( first, "m_nBindOffsetBytes" ), Number( index, "m_nBindOffsetBytes" ) * 31 + Number( draw, "m_nStartIndex" ), Number( draw, "m_nIndexCount" ), draw.GetValueOrDefault( "m_material" ) as string);
	}

	/// <summary>Coordinates of a draw's stream, and what to add to its vertex indices to read them. Null if it has none.</summary>
	public Vector2[] Read( DrawCall draw, out int offset )
	{
		offset = 0;
		if ( !draws.TryGetValue( draw, out var source ) ) return null;
		offset = source.Offset;
		if ( !streams.TryGetValue( source.Buffer, out var uvs ) )
			streams[source.Buffer] = uvs = ReadLightmapUvs( File, control, 0, source.Buffer );
		return uvs;
	}
}
