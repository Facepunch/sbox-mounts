using System;
using System.Buffers.Binary;
using System.Threading;
using System.Threading.Tasks;

namespace Source1.R2;

/// <summary>A Miles event, or several played together, built into a sound event when first loaded.</summary>
internal sealed class MilesSoundLoader( string[] events, bool mono ) : ResourceLoader<SourceGameMount>
{
	protected override object Load() => (Host as Mount)?.Miles is { } bank ? MilesSounds.Create( bank, Path, events, mono ) : null;
}

/// <summary>
/// Titanfall 2's Miles events as s&amp;box sound events, for whatever plays a sound by name (animation events, sound roles).
/// A sound event has one voice, so each variant mixes one source from every one-shot voice of the events at its gain and
/// pitch, cycling through each voice's choices, up to four variants; an event of only loops gives one pass of them. Sources
/// are Bink Audio decoded on load; 5.1 folds to stereo, and third-person and NPC sounds to mono so they sit in the world.
/// Guns play their events voice by voice instead, as the game does (see <see cref="MilesPlayer"/>).
/// </summary>
internal static class MilesSounds
{
	const int MaxVariants = 4;

	/// <summary>Heard from elsewhere in the world rather than as the player's own.</summary>
	internal static bool IsWorld( string name ) => name.Contains( "_3p", StringComparison.OrdinalIgnoreCase ) || name.Contains( "npc", StringComparison.OrdinalIgnoreCase );

	/// <summary>A titan's servo whirs (buddy_Movement_*, exo_*), kept very quiet under its footsteps.</summary>
	const float ServoLevel = 0.1f;

	static bool IsServo( string name ) => name.StartsWith( "buddy_movement_", StringComparison.OrdinalIgnoreCase ) || name.StartsWith( "exo_", StringComparison.OrdinalIgnoreCase );

	internal static SoundEvent Create( MilesBank bank, string path, string[] events, bool mono )
	{
		var layers = events.SelectMany( bank.Layers ).ToList();
		if ( layers.Any( x => !x.Loop ) ) layers.RemoveAll( x => x.Loop );
		// Miles' falloff graph is how far the event carries: the engine's attenuation fades out over the distance its loudest
		// layer takes to drop below -40 dB, as a titan's footsteps and servos die away rather than carrying across the map.
		var reach = layers.Count == 0 ? 0 : layers.Max( x => Enumerable.Range( 1, 200 ).Select( i => i * 100f ).FirstOrDefault( d => x.FalloffAt( d ) < 0.01f ) );
		var level = events.Any( IsServo ) ? ServoLevel : 1;
		var sound = new SoundEvent
		{
			Sounds = [],
			Distance = reach > 0 ? reach : 15000,
			Volume = level,
			Pitch = 1,
			SelectionMode = SoundEvent.SoundSelectionMode.Random,
		};
		// The layers are mixed at their gains up close, so the event's level at a distance is their gains there over that: a
		// titan's servos, loud beside him, are well down by his follow distance, as each layer's graph has them in the game.
		if ( reach > 0 && layers.Sum( x => x.GainAt( 0 ) ) is > 0 and var close )
		{
			sound.FalloffMode = SoundFalloffMode.Curve;
			sound.Falloff = new Curve( Enumerable.Range( 0, 17 ).Select( i => new Curve.Frame( i / 16f, layers.Sum( x => x.GainAt( reach * i / 16f ) ) / close ) ).ToArray() );
		}
		if ( layers.Count > 0 && !Application.IsHeadless )
			_ = FillLogged( sound, bank, path, layers, mono, level );
		return sound;
	}

	/// <summary>Started without waiting, so a source that fails to decode is logged rather than lost with the task.</summary>
	static async Task FillLogged( SoundEvent sound, MilesBank bank, string path, List<MilesBank.Layer> layers, bool mono, float level )
	{
		try
		{
			await Fill( sound, bank, path, layers, mono, level );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Titanfall 2: sound '{path}' was not mixed: {e.Message}" );
		}
	}

	/// <summary>
	/// Decoded and mixed on a worker, the sound's waves added once they're done: decoding a gun's or a soldier's events as they
	/// loaded took seconds of the main thread. Until then the event plays nothing, as an undecoded gun voice is skipped.
	/// </summary>
	static async Task Fill( SoundEvent sound, MilesBank bank, string path, List<MilesBank.Layer> layers, bool mono, float level )
	{
		var mixes = await GameTask.RunInThreadAsync( async () =>
		{
			var decoded = new Dictionary<string, BinkAudio.Pcm?>( StringComparer.OrdinalIgnoreCase );
			async Task<BinkAudio.Pcm?> DecodeAsync( string source )
			{
				if ( decoded.TryGetValue( source, out var pcm ) ) return pcm;
				return decoded[source] = await MilesPlayer.DecodeNowAsync( bank, source );
			}
			var result = new List<(int Variant, byte[] Wav, float Scale, float Seconds)>();
			var variants = Math.Min( MaxVariants, layers.Max( x => x.Sources.Length ) );
			for ( var v = 0; v < variants; v++ )
			{
				var parts = new List<(BinkAudio.Pcm Pcm, float Volume, float Pitch, float Delay)>();
				foreach ( var layer in layers )
				{
					var pcm = await DecodeAsync( layer.Sources[v % layer.Sources.Length] );
					if ( pcm is not { Frames: > 0 } valid ) continue;
					parts.Add( (valid, layer.GainAt( 0 ), layer.PitchAt( _ => 0 ), Math.Max( 0, layer.Delay.At( _ => 0, 0, float.MaxValue ) ) / 1000) );
				}
				if ( parts.Count == 0 ) continue;
				var (mix, scale) = Mix( parts, mono );
				result.Add( (v, Wav( mix ), scale, mix.Frames / (float)mix.SampleRate) );
				await Task.Yield();
			}
			return result;
		} );
		await GameTask.MainThread();
		if ( mixes.Count == 0 ) return;
		// Event gains above unity are kept in the sound event's volume rather than clipped.
		sound.Volume = level * Math.Max( 1, mixes.Max( x => x.Scale ) );
		if ( mixes.Any( x => x.Seconds > 2 ) ) Sounds.ClipTracks.Add( sound );
		sound.Sounds = mixes.Select( x => SoundFile.FromWav( $"{path}.{x.Variant}.vsnd", x.Wav ) ).ToList();
	}

	/// <summary>
	/// The parts summed at their gains and pitches, each starting after its delay as the event runner starts its voice (a titan's
	/// embark plays its end part 0.4 seconds in, its power-up's 2.5), and the volume the result is scaled down by to fit 16 bits.
	/// </summary>
	static (BinkAudio.Pcm Pcm, float Scale) Mix( List<(BinkAudio.Pcm Pcm, float Volume, float Pitch, float Delay)> parts, bool mono )
	{
		var rate = parts.Max( x => x.Pcm.SampleRate );
		var channels = mono ? 1 : 2;
		// A part played at a pitch ratio p reads its source p times as fast.
		var frames = parts.Max( x => (int)(x.Delay * rate) + (int)(x.Pcm.Frames * (double)rate / (x.Pcm.SampleRate * x.Pitch)) );
		var mix = new float[frames * channels];
		foreach ( var (part, volume, pitch, delay) in parts )
		{
			var step = (double)part.SampleRate * pitch / rate;
			var offset = (int)(delay * rate);
			for ( var i = 0; i + offset < frames; i++ )
			{
				var at = i * step;
				var a = (int)at;
				if ( a >= part.Frames ) break;
				var t = (float)(at - a);
				var (l0, r0) = Stereo( part, a );
				var (l1, r1) = Stereo( part, Math.Min( a + 1, part.Frames - 1 ) );
				float l = (l0 + (l1 - l0) * t) * volume, r = (r0 + (r1 - r0) * t) * volume;
				var frame = i + offset;
				if ( mono ) mix[frame] += (l + r) * 0.5f;
				else
				{
					mix[frame * 2] += l;
					mix[frame * 2 + 1] += r;
				}
			}
		}
		var peak = mix.Length == 0 ? 0 : mix.Max( MathF.Abs );
		var scale = peak > short.MaxValue ? peak / short.MaxValue : 1;
		return (new BinkAudio.Pcm( mix.Select( x => (short)Math.Clamp( (int)MathF.Round( x / scale ), -32768, 32767 ) ).ToArray(), channels, rate ), scale);
	}

	/// <summary>5.1 is front left, front right, centre, LFE, surround left, surround right; centre and surrounds fold in at -3 dB.</summary>
	internal static (float L, float R) Stereo( BinkAudio.Pcm pcm, int frame )
	{
		var s = pcm.Samples;
		var o = frame * pcm.Channels;
		return pcm.Channels switch
		{
			1 => (s[o], s[o]),
			>= 6 => (s[o] + 0.707f * (s[o + 2] + s[o + 4]), s[o + 1] + 0.707f * (s[o + 2] + s[o + 5])),
			_ => (s[o], s[o + 1]),
		};
	}

	static byte[] Wav( BinkAudio.Pcm pcm )
	{
		var data = pcm.Samples.Length * 2;
		var bytes = new byte[44 + data];
		var w = new BinaryWriter( new MemoryStream( bytes ) );
		w.Write( "RIFF"u8 );
		w.Write( 36 + data );
		w.Write( "WAVEfmt "u8 );
		w.Write( 16 );
		w.Write( (short)1 );
		w.Write( (short)pcm.Channels );
		w.Write( pcm.SampleRate );
		w.Write( pcm.SampleRate * pcm.Channels * 2 );
		w.Write( (short)(pcm.Channels * 2) );
		w.Write( (short)16 );
		w.Write( "data"u8 );
		w.Write( data );
		foreach ( var sample in pcm.Samples ) w.Write( sample );
		return bytes;
	}
}

/// <summary>
/// Plays a Miles event the way Miles does: every voice at once, each picking one of its sources at random every time, with its
/// step's volume and pitch (and their random ranges), delay and fade-in, a looping voice (loop count 0) until it's stopped and
/// one with a count for that many passes. A world voice's volume follows its falloff graph over the distance to the listener
/// every frame (<see cref="MilesVoices"/>), in place of the engine's attenuation, so close layers carry up close and distant
/// ones only at range; the player's own voices play unspatialised at distance 0. Graphs of game variables read
/// <c>controllers</c> (ManualDistance is the distance; anything not given is 0). Sources decode off the main thread on first
/// use and stay cached; a voice whose source isn't decoded yet is skipped, so <see cref="Preload"/> them first.
/// </summary>
internal static class MilesPlayer
{
	public readonly record struct Voice( SoundHandle Handle );

	static async Task StopAfterLoops( SoundHandle handle, float seconds )
	{
		await GameTask.DelayRealtimeSeconds( seconds );
		if ( handle.IsValid() && !handle.IsStopped ) handle.Stop( 0.05f );
	}

	/// <summary>An event's started voices. Voices still decoding join it once they start, unless it's been stopped by then.</summary>
	public sealed class Voices : List<Voice>
	{
		int _pending;

		public bool Stopped { get; private set; }
		internal bool HasLoop { get; set; }

		/// <summary>Still playing, or waiting for a late voice to finish decoding. False once stopped, finished, or unable to start.</summary>
		public bool IsActive
		{
			get
			{
				if ( Stopped ) return false;
				if ( Interlocked.CompareExchange( ref _pending, 0, 0 ) > 0 ) return true;
				foreach ( var voice in this )
					if ( voice.Handle.IsValid() && !voice.Handle.Finished ) return true;
				return false;
			}
		}

		internal void AddPending() => Interlocked.Increment( ref _pending );

		internal void CompletePending() => Interlocked.Decrement( ref _pending );

		public void Stop( float fade = 0.05f )
		{
			Stopped = true;
			foreach ( var voice in this )
				if ( voice.Handle.IsValid() ) voice.Handle.Stop( fade );
			Clear();
		}
	}

	const int MaxCachedFiles = 128;
	const long MaxCachedFileBytes = 64L * 1024 * 1024;
	const int MaxStagedPcmEntries = 64;
	const long MaxStagedPcmBytes = 32L * 1024 * 1024;

	readonly record struct FileKey( string Source, bool Loop, bool Mono );

	sealed class FileKeyComparer : IEqualityComparer<FileKey>
	{
		public static readonly FileKeyComparer Instance = new();
		public bool Equals( FileKey x, FileKey y ) => x.Loop == y.Loop && x.Mono == y.Mono && string.Equals( x.Source, y.Source, StringComparison.OrdinalIgnoreCase );
		public int GetHashCode( FileKey obj ) => HashCode.Combine( StringComparer.OrdinalIgnoreCase.GetHashCode( obj.Source ), obj.Loop, obj.Mono );
	}

	readonly record struct CachedFile( SoundFile File, float Duration, long Bytes, LinkedListNode<FileKey> Node );
	readonly record struct PreparedPcm( byte[] Bytes, int Channels, int SampleRate )
	{
		public int Frames => Bytes.Length / (Channels * sizeof( short ));
	}
	readonly record struct StagedPcm( PreparedPcm Pcm, long Bytes, LinkedListNode<string> Node );

	static readonly object CacheLock = new();
	// In-flight worker decodes only; removed as soon as the task completes so raw PCM is never retained permanently.
	static readonly Dictionary<string, Task<PreparedPcm?>> InFlight = new( StringComparer.OrdinalIgnoreCase );
	// Bounded staging LRU for preloaded/recently decoded PCM; dropped as soon as a SoundFile is built so we never hold two copies.
	static readonly Dictionary<string, StagedPcm> StagedPcms = new( StringComparer.OrdinalIgnoreCase );
	static readonly LinkedList<string> StagedPcmLru = new();
	static long StagedPcmBytes;
	// Bounded LRU of SoundFiles ready to play across map switches.
	static readonly Dictionary<FileKey, CachedFile> Files = new( FileKeyComparer.Instance );
	static readonly LinkedList<FileKey> FileLru = new();
	static long CachedFileBytes;
	static readonly Dictionary<string, IReadOnlyList<MilesBank.Layer>> Events = new( StringComparer.OrdinalIgnoreCase );

	internal static MilesBank Bank => (Sandbox.Mounting.Directory.Get( "r2" ) as Mount)?.Miles;

	internal static async Task<BinkAudio.Pcm?> DecodeNowAsync( MilesBank bank, string source )
	{
		try
		{
			var bytes = bank.ReadSource( source );
			if ( bytes is null ) return null;
			await Task.Yield();
			return await BinkAudio.DecodeAsync( bytes );
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException )
		{
			Log.Trace( $"Titanfall 2: sound source '{source}' was not decoded: {e.Message}" );
			return null;
		}
	}

	static IReadOnlyList<MilesBank.Layer> Layers( MilesBank bank, string name )
	{
		lock ( Events )
		{
			if ( !Events.TryGetValue( name, out var layers ) ) Events[name] = layers = bank.Layers( name );
			return layers;
		}
	}

	static void StoreStagedPcm( string source, PreparedPcm pcm )
	{
		var bytes = pcm.Bytes.Length;
		if ( bytes > MaxStagedPcmBytes ) return;
		lock ( CacheLock )
		{
			if ( StagedPcms.Remove( source, out var existing ) )
			{
				StagedPcmLru.Remove( existing.Node );
				StagedPcmBytes -= existing.Bytes;
			}
			var node = StagedPcmLru.AddFirst( source );
			StagedPcms[source] = new StagedPcm( pcm, bytes, node );
			StagedPcmBytes += bytes;
			while ( (StagedPcms.Count > MaxStagedPcmEntries || StagedPcmBytes > MaxStagedPcmBytes) && StagedPcmLru.Last is { } oldest )
			{
				StagedPcmLru.RemoveLast();
				if ( StagedPcms.Remove( oldest.Value, out var evicted ) )
					StagedPcmBytes -= evicted.Bytes;
			}
		}
	}

	static bool TryTakeStagedPcm( string source, out PreparedPcm pcm )
	{
		lock ( CacheLock )
		{
			if ( StagedPcms.Remove( source, out var existing ) )
			{
				StagedPcmLru.Remove( existing.Node );
				StagedPcmBytes -= existing.Bytes;
				pcm = existing.Pcm;
				return true;
			}
		}
		pcm = default;
		return false;
	}

	static void RemoveStagedPcm( string source )
	{
		lock ( CacheLock )
		{
			if ( StagedPcms.Remove( source, out var existing ) )
			{
				StagedPcmLru.Remove( existing.Node );
				StagedPcmBytes -= existing.Bytes;
			}
		}
	}

	static bool TryGetCachedFile( FileKey key, out SoundFile file, out float duration )
	{
		lock ( CacheLock )
		{
			if ( Files.TryGetValue( key, out var entry ) )
			{
				if ( entry.File.IsValid() )
				{
					FileLru.Remove( entry.Node );
					FileLru.AddFirst( entry.Node );
					file = entry.File;
					duration = entry.Duration;
					return true;
				}
				Files.Remove( key );
				FileLru.Remove( entry.Node );
				CachedFileBytes -= entry.Bytes;
			}
		}
		file = null;
		duration = 0f;
		return false;
	}

	static bool HasAnyCachedFile( string source, bool loop )
	{
		lock ( CacheLock )
		{
			return (Files.TryGetValue( new FileKey( source, loop, false ), out var stereo ) && stereo.File.IsValid())
				|| (Files.TryGetValue( new FileKey( source, loop, true ), out var mono ) && mono.File.IsValid());
		}
	}

	/// <summary>Prepare interleaved PCM16 on the worker so large soundscapes need no packing on the main thread.</summary>
	static Task<PreparedPcm?> Decode( MilesBank bank, string source )
	{
		lock ( CacheLock )
		{
			if ( InFlight.TryGetValue( source, out var existing ) ) return existing;
			Task<PreparedPcm?> task = null;
			task = GameTask.RunInThreadAsync<PreparedPcm?>( async () =>
			{
				try
				{
					var decoded = await DecodeNowAsync( bank, source );
					if ( decoded is not { Frames: > 0 } samples ) return null;

					if ( samples.Channels > 2 ) await Task.Yield();
					var pcm = PreparePcm( samples );
					StoreStagedPcm( source, pcm );
					return pcm;
				}
				finally
				{
					lock ( CacheLock )
					{
						if ( InFlight.TryGetValue( source, out var current ) && ReferenceEquals( current, task ) )
							InFlight.Remove( source );
					}
				}
			} );
			InFlight[source] = task;
			return task;
		}
	}

	static PreparedPcm PreparePcm( BinkAudio.Pcm pcm )
	{
		var frames = pcm.Frames;
		var channels = Math.Min( pcm.Channels, 2 );
		var bytes = new byte[frames * channels * sizeof( short )];
		if ( pcm.Channels <= 2 )
		{
			System.Buffer.BlockCopy( pcm.Samples, 0, bytes, 0, bytes.Length );
			return new PreparedPcm( bytes, channels, pcm.SampleRate );
		}

		// Fold directly into the final buffer instead of keeping a second stereo array.
		for ( var i = 0; i < frames; i++ )
		{
			var (l, r) = MilesSounds.Stereo( pcm, i );
			var frame = bytes.AsSpan( i * 2 * sizeof( short ) );
			BinaryPrimitives.WriteInt16LittleEndian( frame, ToSample( l ) );
			BinaryPrimitives.WriteInt16LittleEndian( frame[sizeof( short )..], ToSample( r ) );
		}
		return new PreparedPcm( bytes, channels, pcm.SampleRate );

		static short ToSample( float value ) => (short)Math.Clamp( (int)MathF.Round( value ), short.MinValue, short.MaxValue );
	}

	/// <summary>Starts decoding every source the events can play.</summary>
	public static void Preload( IEnumerable<string> events )
	{
		if ( Bank is not { } bank || Application.IsDedicatedServer ) return;
		foreach ( var layer in events.Where( x => !string.IsNullOrEmpty( x ) ).SelectMany( x => Layers( bank, x ) ) )
		{
			foreach ( var source in layer.Sources )
			{
				if ( HasAnyCachedFile( source, layer.Loop ) ) continue;
				lock ( CacheLock )
				{
					if ( StagedPcms.ContainsKey( source ) || InFlight.ContainsKey( source ) ) continue;
				}
				Decode( bank, source );
			}
		}
	}

	/// <summary>
	/// The far echo after a shot: the shared exterior tails (Weapon_GenericTail_Exterior*) the guns' events layer on, delayed and
	/// pitched down. Switched off for now; set true to hear them again.
	/// </summary>
	public static bool PlayFarEcho = false;

	/// <summary>Starts the event's voices on <paramref name="from"/>, those <paramref name="include"/> keeps.</summary>
	public static Voices Play( string name, GameObject from, bool world, Func<MilesBank.Layer, bool> include = null,
		IReadOnlyDictionary<string, float> controllers = null, float volumeScale = 1f, bool captions = true, float? seekFraction = null )
	{
		var voices = new Voices();
		if ( string.IsNullOrEmpty( name ) || Bank is not { } bank || Application.IsDedicatedServer || !from.IsValid() ) return voices;
		var requestedAt = RealTime.Now;
		var distance = world ? from.WorldPosition.Distance( Sound.Listener.Position ) : 0;
		float Controller( string controller ) => controller.EndsWith( "Distance", StringComparison.OrdinalIgnoreCase ) ? distance
			: controllers?.GetValueOrDefault( controller ) ?? 0;
		static float Spread( float range ) => range == 0 ? 0 : (Random.Shared.NextSingle() * 2 - 1) * range;
		foreach ( var layer in Layers( bank, name ) )
		{
			if ( include is not null && !include( layer ) ) continue;
			if ( !PlayFarEcho && layer.Sources.All( x => x.StartsWith( "Weapon_GenericTail", StringComparison.OrdinalIgnoreCase ) ) ) continue;
			var source = layer.Sources[Random.Shared.Next( layer.Sources.Length )];
			var key = new FileKey( source, layer.Loop, world );
			if ( TryGetCachedFile( key, out var cachedFile, out var cachedDuration ) )
			{
				Start( layer, source, cachedFile, cachedDuration );
				continue;
			}
			if ( TryTakeStagedPcm( source, out var staged ) )
			{
				var (file, duration) = CreateAndCacheFile( key, staged );
				Start( layer, source, file, duration );
				continue;
			}
			var decoding = Decode( bank, source );
			if ( decoding.IsCompleted )
			{
				if ( decoding is { IsCompletedSuccessfully: true, Result: { } pcm } )
				{
					RemoveStagedPcm( source );
					var (file, duration) = CreateAndCacheFile( key, pcm );
					Start( layer, source, file, duration );
				}
			}
			// Its audio still decoding on the worker, as for an event's first play, it starts once that's in if it's soon: a line said
			// once in a while (a titan's embark) would otherwise never be heard the first time.
			else
			{
				voices.AddPending();
				Late( decoding, layer, source, key );
			}
		}
		return voices;

		async void Late( Task<PreparedPcm?> decoding, MilesBank.Layer layer, string source, FileKey key )
		{
			try
			{
				var until = RealTime.Now + LateWindow;
				while ( !voices.Stopped && !decoding.IsCompleted && RealTime.Now < until )
					await GameTask.DelaySeconds( 0.02f );
				if ( decoding is { IsCompletedSuccessfully: true, Result: { } pcm } && from.IsValid() && !voices.Stopped )
				{
					RemoveStagedPcm( source );
					if ( !TryGetCachedFile( key, out var file, out var duration ) )
						(file, duration) = CreateAndCacheFile( key, pcm );
					Start( layer, source, file, duration );
				}
			}
			catch ( Exception e )
			{
				Log.Warning( $"MilesSound: late play failed for '{source}': {e.Message}" );
			}
			finally
			{
				voices.CompletePending();
			}
		}

		void Start( MilesBank.Layer layer, string source, SoundFile file, float duration )
		{
			var gain = layer.Gain * MilesBank.Layer.Db( Math.Clamp( layer.VolumeDb( Controller ) + Spread( layer.VolumeRandom ), -96, 24 ) );
			var effectiveGain = gain * volumeScale;
			if ( effectiveGain <= 0 ) return;
			var pitch = layer.PitchAt( Controller ) * MathF.Pow( 2, Math.Clamp( Spread( layer.PitchRandom ), -40, 40 ) / 12 );
			var delay = Math.Max( 0, layer.Delay.At( Controller, 0, float.MaxValue ) + Spread( layer.DelayRandom ) ) / 1000;
			var fade = Math.Max( 0, layer.FadeIn.At( Controller, 0, float.MaxValue ) ) / 1000;
			var position = 0f;
			if ( seekFraction is float fraction )
			{
				var elapsed = RealTime.Now - requestedAt;
				position = fraction * duration + Math.Max( 0, elapsed - delay ) * pitch;
				if ( position >= duration ) return;
				delay = Math.Max( 0, delay - elapsed );
			}

			var handle = Sound.PlayFile( file, effectiveGain * layer.FalloffAt( distance ), pitch, delay, fade );
			if ( !handle.IsValid() ) return;
			if ( position > 0 ) handle.Time = position;
			handle.Parent = from;
			handle.FollowParent = true;
			handle.LocalTransform = Transform.Zero;
			// Miles' falloff graph is the attenuation; the engine's would come on top of it.
			handle.DistanceAttenuation = false;
			if ( !world ) handle.SpacialBlend = 0;
			else if ( layer.Falloff is not null ) from.GetOrAddComponent<MilesVoices>().Add( handle, layer, effectiveGain );
			// Its subtitle, while it's within earshot.
			if ( captions && (!world || layer.FalloffAt( distance ) > 0.05f) ) Captions.Show( from, source, delay + (duration - position) / pitch );
			voices.HasLoop |= layer.Loops == 0;
			voices.Add( new Voice( handle ) );
			if ( layer.Loops > 1 )
				_ = StopAfterLoops( handle, delay + (layer.Loops * duration - position) / pitch );
		}
	}

	/// <summary>How long a voice can wait for its audio and still start, as a clip's late sounds do.</summary>
	const float LateWindow = 0.5f;

	static byte[] MixToMono( PreparedPcm stereo )
	{
		var frames = stereo.Frames;
		var mono = new byte[frames * sizeof( short )];
		for ( var i = 0; i < frames; i++ )
		{
			var frame = stereo.Bytes.AsSpan( i * 2 * sizeof( short ) );
			var left = BinaryPrimitives.ReadInt16LittleEndian( frame );
			var right = BinaryPrimitives.ReadInt16LittleEndian( frame[sizeof( short )..] );
			var sample = (short)MathF.Round( (left + right) * 0.5f );
			BinaryPrimitives.WriteInt16LittleEndian( mono.AsSpan( i * sizeof( short ) ), sample );
		}
		return mono;
	}

	static (SoundFile File, float Duration) CreateAndCacheFile( FileKey key, PreparedPcm pcm )
	{
		if ( TryGetCachedFile( key, out var existing, out var existingDuration ) )
			return (existing, existingDuration);

		var channels = key.Mono ? 1 : pcm.Channels;
		var bytes = channels == pcm.Channels ? pcm.Bytes : MixToMono( pcm );
		var file = SoundFile.FromPcm( $"miles/{key.Source}{(key.Loop ? ".loop" : "")}{(key.Mono ? ".mono" : "")}.vsnd", bytes,
			new SoundFile.PcmOptions { Channels = channels, Rate = (uint)pcm.SampleRate, Bits = 16, Loop = key.Loop } );
		var duration = pcm.SampleRate > 0 ? pcm.Frames / (float)pcm.SampleRate : 0f;
		var byteSize = (long)bytes.Length;
		if ( byteSize <= MaxCachedFileBytes )
		{
			lock ( CacheLock )
			{
				if ( Files.Remove( key, out var previous ) )
				{
					FileLru.Remove( previous.Node );
					CachedFileBytes -= previous.Bytes;
				}
				var node = FileLru.AddFirst( key );
				Files[key] = new CachedFile( file, duration, byteSize, node );
				CachedFileBytes += byteSize;
				while ( (Files.Count > MaxCachedFiles || CachedFileBytes > MaxCachedFileBytes) && FileLru.Last is { } oldest )
				{
					FileLru.RemoveLast();
					if ( Files.Remove( oldest.Value, out var evicted ) )
						CachedFileBytes -= evicted.Bytes;
				}
			}
		}
		return (file, duration);
	}
}

/// <summary>
/// Keeps the world Miles voices an object plays at their falloff graph's volume for the listener's distance each frame, as
/// Miles' 3D update does. Voices drop out once they stop; if the object goes first they keep their last volume.
/// </summary>
[Hide]
public sealed class MilesVoices : Component
{
	readonly List<(SoundHandle Handle, MilesBank.Layer Layer, float Gain)> _voices = [];

	internal void Add( SoundHandle handle, MilesBank.Layer layer, float gain ) => _voices.Add( (handle, layer, gain) );

	protected override void OnUpdate()
	{
		if ( _voices.Count == 0 ) return;
		var listener = Sound.Listener.Position;
		_voices.RemoveAll( x => !x.Handle.IsValid() || x.Handle.IsStopped );
		foreach ( var (handle, layer, gain) in _voices )
			handle.Volume = gain * layer.FalloffAt( handle.Position.Distance( listener ) );
	}
}
