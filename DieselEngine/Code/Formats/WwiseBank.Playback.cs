namespace Diesel;

sealed partial class WwiseBank
{
	public sealed record Cue( float Start, float End, string Label );
	public sealed record RenderedAudio( byte[] Wav, Cue[] Cues );
	readonly Dictionary<uint, (uint[] Playlist, bool Sequence, int Transition)> playlists = [];
	// Version-62 random/sequence containers end in a child table and ordered playlist.
	(uint[] Playlist, bool Sequence, int Transition) Playlist( uint id )
	{
		if ( playlists.TryGetValue( id, out var cached ) ) return cached;
		var bytes = objects[id].Data;
		var d = new BinaryData( bytes );
		// Read trailing playlists directly; they can reference another container's sounds.
		for ( int p = 24; p + 6 <= bytes.Length; p++ )
		{
			int count = d.Int( p );
			if ( count < 0 || count > 4096 || (long)p + 6 + count * 4 > bytes.Length ) continue;
			int entries = d.UShort( p + 4 + count * 4 );
			if ( entries == 0 || (long)p + 6 + count * 4 + entries * 8 != bytes.Length ) continue;
			if ( bytes[p - 6] > 1 || bytes.AsSpan( p - 5, 5 ).ContainsAnyExcept( (byte)0, (byte)1 ) ) continue;
			var authoredChildren = Enumerable.Range( 0, count ).Select( i => d.UInt( p + 4 + i * 4 ) ).ToArray();
			var playlist = Enumerable.Range( 0, entries ).Select( i => d.UInt( p + 6 + count * 4 + i * 8 ) ).ToArray();
			if ( authoredChildren.Concat( playlist ).Any( child => !objects.TryGetValue( child, out var node ) || node.Type is not (2 or 5 or 6) ) ) continue;
			return playlists[id] = (playlist, bytes[p - 6] == 1, bytes[p - 8]);
		}
		throw new InvalidDataException( "Unsupported Wwise playlist layout." );
	}

	/// <summary>Render finite event variants, preserving sample-accurate sequences and simultaneous play actions.</summary>
	public IEnumerable<byte[]> Render( string name ) => Render( Hash( name ), name );

	public IEnumerable<byte[]> Render( uint eventId, string name ) => RenderWithCues( eventId, name ).Select( audio => audio.Wav );

	public IEnumerable<RenderedAudio> RenderWithCues( uint eventId, string name )
	{
		var mediaIds = Resolve( eventId, name );
		var decoded = mediaIds.ToDictionary( id => id, ReadPcm );
		for ( int variant = 0; variant < Math.Min( 16, mediaIds.Length ); variant++ )
		{
			var pcm = Pcm.Mix( Layers( eventId, variant, decoded ) );
			yield return new( pcm.Wav(), pcm.Cues );
		}
	}

	Pcm ReadPcm( uint id )
	{
		var media = ReadMedia( id );
		WwiseMarkers.Marker[] markers;
		try { markers = WwiseMarkers.Read( media ); }
		catch ( InvalidDataException ) { markers = []; } // Optional metadata must not suppress playable audio.
		return Pcm.Read( WwiseAdpcm.Decode( media ), markers );
	}

	/// <summary>
	/// One take per simultaneous play action for independent looping. Uses first variants without start delays.
	/// </summary>
	public List<byte[]> RenderLoopLayers( uint eventId, string name )
	{
		var decoded = Resolve( eventId, name ).ToDictionary( id => id, ReadPcm );
		return Layers( eventId, 0, decoded ).Where( l => l.Pcm.Samples.Length > 0 ).Select( l => l.Pcm.Wav() ).ToList();
	}

	List<(Pcm Pcm, float Delay)> Layers( uint eventId, int variant, Dictionary<uint, Pcm> decoded )
	{
		var entry = new BinaryData( objects[eventId].Data );
		var active = new HashSet<uint>();
		Pcm Node( uint id )
		{
			if ( !active.Add( id ) ) throw new InvalidDataException( "Cyclic Wwise playback." );
			var node = objects[id];
			Pcm pcm;
			if ( node.Type == 2 ) pcm = decoded[new BinaryData( node.Data ).UInt( 8 )];
			else
			{
				var (playlist, sequence, transition) = Playlist( id );
				// Trigger-rate automatic containers are clocked by the gameplay shot callbacks.
				pcm = sequence && transition == 4
					? Pcm.Join( playlist.Select( Node ).ToArray() )
					: Node( playlist[variant % playlist.Length] );
			}
			active.Remove( id );
			return pcm;
		}
		var layers = new List<(Pcm Pcm, float Delay)>();
		for ( int i = 0; i < entry.Int( 0 ); i++ )
		{
			var action = objects[entry.UInt( 4 + i * 4 )].Data;
			if ( action[1] != 4 ) continue;
			var a = new BinaryData( action );
			float delay = 0;
			int count = action[6];
			a.Check( 7, count * 5 );
			for ( int j = 0; j < count; j++ )
				if ( action[7 + j] == 0x0d ) delay = a.Int( 7 + count + j * 4 ) / 1000f;
			layers.Add( (Node( a.UInt( 2 ) ), delay) );
		}
		return layers;
	}

	sealed record Pcm( float[] Samples, Cue[] Cues )
	{
		const int Rate = 44100;
		public static Pcm Read( byte[] wav, WwiseMarkers.Marker[] markers )
		{
			int channels = BitConverter.ToInt16( wav, 22 ), rate = BitConverter.ToInt32( wav, 24 );
			int frames = (wav.Length - 44) / (channels * 2);
			var samples = new float[(int)((long)frames * Rate / rate) * 2];
			for ( int i = 0; i < samples.Length / 2; i++ )
				for ( int ch = 0; ch < 2; ch++ )
				{
					float source = (float)i * rate / Rate;
					int lo = Math.Min( (int)source, frames - 1 ), hi = Math.Min( lo + 1, frames - 1 );
					float a = BitConverter.ToInt16( wav, 44 + (lo * channels + Math.Min( ch, channels - 1 )) * 2 ) / 32768f;
					float b = BitConverter.ToInt16( wav, 44 + (hi * channels + Math.Min( ch, channels - 1 )) * 2 ) / 32768f;
					samples[i * 2 + ch] = a + (b - a) * (source - lo);
				}
			float duration = (float)samples.Length / (Rate * 2);
			var cues = markers.Select( (m, i) => new Cue( m.Time,
				i + 1 < markers.Length ? Math.Min( duration, markers[i + 1].Time ) : duration, m.Label ) )
				.Where( c => c.Start >= 0 && c.End > c.Start ).ToArray();
			return new( samples, cues );
		}
		public static Pcm Join( Pcm[] clips )
		{
			float offset = 0;
			var cues = new List<Cue>();
			foreach ( var clip in clips )
			{
				cues.AddRange( clip.Cues.Select( c => c with { Start = c.Start + offset, End = c.End + offset } ) );
				offset += (float)clip.Samples.Length / (Rate * 2);
			}
			return new( clips.SelectMany( c => c.Samples ).ToArray(), cues.ToArray() );
		}
		public static Pcm Mix( List<(Pcm Pcm, float Delay)> layers )
		{
			int Offset( float delay ) => (int)(Math.Max( 0, delay ) * Rate) * 2;
			var result = new float[layers.Max( l => l.Pcm.Samples.Length + Offset( l.Delay ) )];
			foreach ( var (pcm, delay) in layers )
				for ( int i = 0, offset = Offset( delay ); i < pcm.Samples.Length; i++ ) result[offset + i] += pcm.Samples[i];
			var cues = layers.SelectMany( l =>
			{
				float offset = (float)Offset( l.Delay ) / (Rate * 2);
				return l.Pcm.Cues.Select( c => c with { Start = c.Start + offset, End = c.End + offset } );
			} ).OrderBy( c => c.Start ).ToArray();
			return new( result, cues );
		}
		public byte[] Wav()
		{
			using var stream = new MemoryStream();
			using var w = new BinaryWriter( stream );
			w.Write( 0x46464952 ); w.Write( 36 + Samples.Length * 2 ); w.Write( 0x45564157 );
			w.Write( 0x20746d66 ); w.Write( 16 ); w.Write( (short)1 ); w.Write( (short)2 );
			w.Write( Rate ); w.Write( Rate * 4 ); w.Write( (short)4 ); w.Write( (short)16 );
			w.Write( 0x61746164 ); w.Write( Samples.Length * 2 );
			foreach ( var sample in Samples ) w.Write( (short)Math.Clamp( sample * 32767, -32768, 32767 ) );
			return stream.ToArray();
		}
	}
}
