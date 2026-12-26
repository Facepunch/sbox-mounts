using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Threading;

namespace Respawn.R5;

/// <summary>Loads an Apex Legends Miles Sound System event into an s&amp;box <see cref="SoundEvent"/>.</summary>
internal sealed class ApexSoundLoader( string eventName, bool mono ) : ResourceLoader<ApexMount>
{
	protected override object Load() => Host.Miles is { } bank ? ApexSounds.Create( bank, Path, eventName, mono ) : null;
}

/// <summary>
/// Wraps Apex Legends' Miles v50 events into s&amp;box <see cref="SoundEvent"/>s, decoding RAD Audio (RADA) and
/// Bink Audio (1FCB) sources on worker threads and mixing simultaneous layers cleanly into 16-bit PCM WAVs.
/// </summary>
internal static class ApexSounds
{
	private const int MaxVariants = 4;

	internal static SoundEvent Create( ApexMilesBank bank, string path, string eventName, bool mono )
	{
		var allLayers = bank.GetEventLayers( eventName );
		var selected = SelectStaticLayers( allLayers );
		var reach = selected.Count == 0 ? 0f : selected.Max( l => l.ComputeReachDistance() );
		var sound = new SoundEvent
		{
			Sounds = [],
			Distance = reach > 0f ? reach : (mono ? 4500f : 15000f),
			Volume = 1,
			Pitch = 1,
			SelectionMode = SoundEvent.SoundSelectionMode.Random,
		};

		if ( reach > 0f && selected.Any( l => l.Falloff is not null ) )
		{
			var close = selected.Sum( l => l.EvaluateLinearGain( 100f, randomize: false ) * l.FalloffAt( 0f ) );
			if ( close > 0.001f )
			{
				sound.FalloffMode = SoundFalloffMode.Curve;
				sound.Falloff = new Curve( Enumerable.Range( 0, 17 )
					.Select( i => new Curve.Frame( i / 16f, Math.Clamp( selected.Sum( l => l.EvaluateLinearGain( 100f, randomize: false ) * l.FalloffAt( reach * i / 16f ) ) / close, 0f, 1f ) ) )
					.ToArray() );
			}
		}

		if ( selected.Count > 0 && !Application.IsHeadless )
			_ = FillAsync( sound, bank, path, eventName, selected, mono );

		return sound;
	}

	private static List<ApexMilesBank.EventLayer> SelectStaticLayers( ApexMilesBank.EventLayer[] allLayers )
	{
		var result = new List<ApexMilesBank.EventLayer>();
		if ( allLayers.Length == 0 ) return result;

		ApexMilesBank.EventLayer bestTail = null;
		foreach ( var l in allLayers )
		{
			if ( l.IsLowAmmo ) continue;
			if ( l.IsTail )
			{
				if ( bestTail is null || (bestTail.IsInteriorTail && !l.IsInteriorTail) )
					bestTail = l;
				continue;
			}
			result.Add( l );
		}
		if ( bestTail is not null )
			result.Add( bestTail );
		if ( result.Count == 0 )
			result.Add( allLayers[0] );
		return result;
	}

	private static async Task FillAsync( SoundEvent sound, ApexMilesBank bank, string path, string eventName, List<ApexMilesBank.EventLayer> layers, bool mono )
	{
		try
		{
			var variants = await GameTask.RunInThreadAsync( () =>
			{
				if ( layers.Count == 0 )
					return [];

				var hasCore = layers.Any( l => !l.IsTail );
				var maxSrc = layers.Max( l => l.Sources.Length );
				var count = Math.Min( MaxVariants, Math.Max( 1, maxSrc ) );
				var decoded = new Dictionary<string, BinkAudio.Pcm?>( StringComparer.OrdinalIgnoreCase );
				BinkAudio.Pcm? Decode( string s ) => decoded.TryGetValue( s, out var p ) ? p : decoded[s] = ApexMilesPlayer.DecodeNow( bank, s );

				var list = new List<(int Index, byte[] Wav, float Seconds)>();
				for ( var v = 0; v < count; v++ )
				{
					var parts = new List<(BinkAudio.Pcm Pcm, float Gain, float Pitch)>();
					foreach ( var layer in layers )
					{
						var src = layer.Sources[v % layer.Sources.Length];
						var gain = layer.EvaluateLinearGain( 100f, randomize: false );
						if ( layer.IsTail && hasCore )
							gain *= 0.45f;
						if ( gain <= 0.001f ) continue;
						var pitch = layer.EvaluatePitch( 100f, randomize: false );
						if ( Decode( src ) is { Frames: > 0 } pcm )
							parts.Add( (pcm, gain, pitch) );
					}
					if ( parts.Count == 0 )
						continue;

					var mixed = MixParts( parts, mono );
					list.Add( (v, EncodeWav( mixed ), mixed.Frames / (float)Math.Max( 1, mixed.SampleRate )) );
				}
				return list;
			} );

			await GameTask.MainThread();
			if ( variants.Count == 0 )
				return;

			if ( variants.Any( v => v.Seconds > 2 ) )
				Sounds.ClipTracks.Add( sound );

			sound.Sounds = variants.Select( v => SoundFile.FromWav( $"{path}.{v.Index}.vsnd", v.Wav ) ).ToList();
		}
		catch ( Exception e )
		{
			Log.Trace( $"Apex Legends: sound '{eventName}' was not decoded: {e.Message}" );
		}
	}

	internal static (float L, float R) Stereo( BinkAudio.Pcm pcm, int frame )
	{
		var s = pcm.Samples;
		var o = frame * pcm.Channels;
		return pcm.Channels switch
		{
			1 => (s[o], s[o]),
			4 => (0.707f * (s[o] + s[o + 2]), 0.707f * (s[o + 1] + s[o + 3])),
			>= 6 => (s[o] + 0.707f * (s[o + 2] + s[o + 4]), s[o + 1] + 0.707f * (s[o + 2] + s[o + 5])),
			_ => (s[o], s[o + 1]),
		};
	}

	private static BinkAudio.Pcm MixParts( List<(BinkAudio.Pcm Pcm, float Gain, float Pitch)> parts, bool mono )
	{
		var rate = parts.Max( p => p.Pcm.SampleRate );
		var outCh = mono ? 1 : 2;
		var frames = parts.Max( p => (int)(p.Pcm.Frames * (double)rate / Math.Max( 1.0, p.Pcm.SampleRate * p.Pitch )) );
		if ( frames <= 0 )
			return new BinkAudio.Pcm( [], outCh, rate );

		var mix = new float[frames * outCh];
		foreach ( var (part, gain, pitch) in parts )
		{
			var step = (double)part.SampleRate * pitch / rate;
			for ( var i = 0; i < frames; i++ )
			{
				var at = i * step;
				var a = (int)at;
				if ( a >= part.Frames ) break;
				var t = (float)(at - a);
				var (l0, r0) = Stereo( part, a );
				var (l1, r1) = Stereo( part, Math.Min( a + 1, part.Frames - 1 ) );
				var l = (l0 + (l1 - l0) * t) * gain;
				var r = (r0 + (r1 - r0) * t) * gain;
				if ( outCh == 1 )
				{
					mix[i] += (l + r) * 0.5f;
				}
				else
				{
					mix[i * 2] += l;
					mix[i * 2 + 1] += r;
				}
			}
		}

		var peak = 0f;
		for ( var i = 0; i < mix.Length; i++ )
		{
			var a = MathF.Abs( mix[i] );
			if ( a > peak ) peak = a;
		}
		var scale = peak > short.MaxValue ? short.MaxValue / peak : 1f;
		var samples = new short[mix.Length];
		for ( var i = 0; i < mix.Length; i++ )
			samples[i] = (short)Math.Clamp( (int)MathF.Round( mix[i] * scale ), short.MinValue, short.MaxValue );

		return new BinkAudio.Pcm( samples, outCh, rate );
	}

	private static byte[] EncodeWav( BinkAudio.Pcm pcm )
	{
		var ch = Math.Max( 1, pcm.Channels );
		var dataBytes = pcm.Samples.Length * 2;
		var wav = new byte[44 + dataBytes];

		wav[0] = (byte)'R'; wav[1] = (byte)'I'; wav[2] = (byte)'F'; wav[3] = (byte)'F';
		BinaryPrimitives.WriteInt32LittleEndian( wav.AsSpan( 4 ), 36 + dataBytes );
		wav[8] = (byte)'W'; wav[9] = (byte)'A'; wav[10] = (byte)'V'; wav[11] = (byte)'E';
		wav[12] = (byte)'f'; wav[13] = (byte)'m'; wav[14] = (byte)'t'; wav[15] = (byte)' ';
		BinaryPrimitives.WriteInt32LittleEndian( wav.AsSpan( 16 ), 16 );
		BinaryPrimitives.WriteInt16LittleEndian( wav.AsSpan( 20 ), 1 );
		BinaryPrimitives.WriteInt16LittleEndian( wav.AsSpan( 22 ), (short)ch );
		BinaryPrimitives.WriteInt32LittleEndian( wav.AsSpan( 24 ), pcm.SampleRate );
		BinaryPrimitives.WriteInt32LittleEndian( wav.AsSpan( 28 ), pcm.SampleRate * ch * 2 );
		BinaryPrimitives.WriteInt16LittleEndian( wav.AsSpan( 32 ), (short)(ch * 2) );
		BinaryPrimitives.WriteInt16LittleEndian( wav.AsSpan( 34 ), 16 );
		wav[36] = (byte)'d'; wav[37] = (byte)'a'; wav[38] = (byte)'t'; wav[39] = (byte)'a';
		BinaryPrimitives.WriteInt32LittleEndian( wav.AsSpan( 40 ), dataBytes );

		var dst = 44;
		var samples = pcm.Samples;
		for ( var i = 0; i < samples.Length; i++ )
		{
			BinaryPrimitives.WriteInt16LittleEndian( wav.AsSpan( dst ), samples[i] );
			dst += 2;
		}

		return wav;
	}
}

/// <summary>
/// Direct multi-layer Miles Sound System player for Apex Legends weapons, vehicles, and interactive entities.
/// Decodes RADA/BinkA sources asynchronously on worker threads, caches them as <see cref="SoundFile"/>s, and plays
/// all simultaneous layers of an event (1P stereo unspatialized, 3P mono world-spatialized).
/// </summary>
internal static class ApexMilesPlayer
{
	private static readonly ConcurrentDictionary<string, Task<BinkAudio.Pcm?>> Decoded = new( StringComparer.OrdinalIgnoreCase );
	private static readonly ConcurrentDictionary<(string Source, bool Mono), byte[]> EncodedPcm = new();
	private static readonly ConcurrentQueue<(ApexMilesBank Bank, string Source, TaskCompletionSource<BinkAudio.Pcm?> Tcs)> DecodeQueue = new();
	private static int _activeDecodeWorkers;
	private const int MaxConcurrentDecodes = 2;
	private static readonly Dictionary<(string Source, bool Loop, bool Mono, int OffsetMs), SoundFile> Files = [];
	private static readonly Dictionary<SoundHandle, (ApexMilesBank.EventLayer Layer, float BaseScale, float BasePitch)> DynamicAmmoVoices = [];

	internal static ApexMilesBank Bank => (Sandbox.Mounting.Directory.Get( "r5" ) as ApexMount)?.Miles;

	internal static BinkAudio.Pcm? DecodeNow( ApexMilesBank bank, string source )
	{
		var pcm = bank.DecodeSource( source );
		if ( pcm is { Channels: > 2 } wide )
			return FoldToStereo( wide );
		return pcm;
	}

	internal static Task<BinkAudio.Pcm?> DecodeAsync( ApexMilesBank bank, string source, bool preEncodeMono = false, bool preEncodeStereo = false ) =>
		Decoded.GetOrAdd( source, s =>
		{
			var tcs = new TaskCompletionSource<BinkAudio.Pcm?>( TaskCreationOptions.RunContinuationsAsynchronously );
			DecodeQueue.Enqueue( (bank, s, tcs) );
			PumpDecodeWorkers( preEncodeMono, preEncodeStereo );
			return tcs.Task;
		} );

	private static void PumpDecodeWorkers( bool preEncodeMono, bool preEncodeStereo )
	{
		while ( !DecodeQueue.IsEmpty )
		{
			var cur = System.Threading.Interlocked.CompareExchange( ref _activeDecodeWorkers, 0, 0 );
			if ( cur >= MaxConcurrentDecodes )
				return;
			if ( System.Threading.Interlocked.CompareExchange( ref _activeDecodeWorkers, cur + 1, cur ) != cur )
				continue;

			_ = GameTask.RunInThreadAsync( () =>
			{
				try
				{
					while ( DecodeQueue.TryDequeue( out var job ) )
					{
						BinkAudio.Pcm? pcm = null;
						try
						{
							pcm = DecodeNow( job.Bank, job.Source );
							if ( pcm is { Frames: > 0 } valid )
							{
								// Pre-pack 16-bit PCM bytes on the worker thread so the main thread never iterates millions of samples!
								if ( preEncodeMono )
									EncodedPcm.TryAdd( (job.Source, true), PackPcmBytes( valid, mono: true ) );
								if ( preEncodeStereo )
									EncodedPcm.TryAdd( (job.Source, false), PackPcmBytes( valid, mono: false ) );
							}
						}
						catch { }
						job.Tcs.TrySetResult( pcm );
					}
				}
				finally
				{
					Interlocked.Decrement( ref _activeDecodeWorkers );
					if ( !DecodeQueue.IsEmpty )
						PumpDecodeWorkers( preEncodeMono, preEncodeStereo );
				}
			} );
			return;
		}
	}

	private static byte[] PackPcmBytes( BinkAudio.Pcm pcm, bool mono )
	{
		var outFrames = Math.Max( 1, pcm.Frames );
		var channels = mono ? 1 : Math.Min( pcm.Channels, 2 );
		var bytes = new byte[outFrames * channels * 2];
		for ( var i = 0; i < outFrames; i++ )
		{
			var (l, r) = ApexSounds.Stereo( pcm, i );
			if ( channels == 1 )
			{
				var s = (short)Math.Clamp( (int)MathF.Round( pcm.Channels == 1 ? l : (l + r) * 0.5f ), short.MinValue, short.MaxValue );
				BinaryPrimitives.WriteInt16LittleEndian( bytes.AsSpan( i * 2 ), s );
			}
			else
			{
				BinaryPrimitives.WriteInt16LittleEndian( bytes.AsSpan( i * 4 ), (short)Math.Clamp( (int)MathF.Round( l ), short.MinValue, short.MaxValue ) );
				BinaryPrimitives.WriteInt16LittleEndian( bytes.AsSpan( i * 4 + 2 ), (short)Math.Clamp( (int)MathF.Round( r ), short.MinValue, short.MaxValue ) );
			}
		}
		return bytes;
	}

	private static BinkAudio.Pcm FoldToStereo( BinkAudio.Pcm pcm )
	{
		var samples = new short[pcm.Frames * 2];
		for ( var i = 0; i < pcm.Frames; i++ )
		{
			var (l, r) = ApexSounds.Stereo( pcm, i );
			samples[i * 2] = (short)Math.Clamp( (int)MathF.Round( l ), short.MinValue, short.MaxValue );
			samples[i * 2 + 1] = (short)Math.Clamp( (int)MathF.Round( r ), short.MinValue, short.MaxValue );
		}
		return new BinkAudio.Pcm( samples, 2, pcm.SampleRate );
	}

	private static bool IsIndoors( Scene scene, Vector3 pos )
	{
		if ( scene is null ) return false;
		var tr = scene.Trace.Ray( pos + Vector3.Up * 32f, pos + Vector3.Up * 420f )
			.WithTag( "world" )
			.Run();
		return tr.Hit;
	}

	private static List<ApexMilesBank.EventLayer> SelectPlaybackLayers( ApexMilesBank.EventLayer[] allLayers, bool indoors, bool loop, float ammoClipPct )
	{
		var core = new List<ApexMilesBank.EventLayer>();
		var tails = new List<ApexMilesBank.EventLayer>();
		var lowAmmo = new List<ApexMilesBank.EventLayer>();

		for ( var i = 0; i < allLayers.Length; i++ )
		{
			var l = allLayers[i];
			if ( l.Sources.Length == 0 ) continue;
			if ( l.IsLowAmmo )
				lowAmmo.Add( l );
			else if ( l.IsTail )
				tails.Add( l );
			else
				core.Add( l );
		}

		var selected = new List<ApexMilesBank.EventLayer>( core.Count + 2 );
		selected.AddRange( core );

		// Play 1 matching environmental/reverb tail layer (interior when under a roof, exterior outdoors)
		// instead of dropping all environmental layers or stacking all 14 zone variants at once!
		if ( tails.Count > 0 )
		{
			var matching = new List<ApexMilesBank.EventLayer>();
			foreach ( var t in tails )
				if ( t.IsInteriorTail == indoors ) matching.Add( t );
			var pool = matching.Count > 0 ? matching : tails;
			selected.Add( pool[Random.Shared.Next( pool.Count )] );
		}

		// Low-ammo layers: for looping automatic fire, keep them attached at live AmmoClipPct gain so they fade in smoothly;
		// for one-shots, only include them when the magazine is actually low!
		foreach ( var la in lowAmmo )
		{
			if ( loop || la.EvaluateLinearGain( ammoClipPct, randomize: false ) > 0.001f )
				selected.Add( la );
		}

		if ( selected.Count == 0 && allLayers.Length > 0 )
			selected.Add( allLayers[0] );

		return selected;
	}

	internal static void ApplyDistanceFalloff( SoundHandle h, ApexMilesBank.EventLayer layer )
	{
		var reach = layer.ComputeReachDistance();
		if ( reach > 0f )
		{
			h.Distance = reach;
			if ( layer.InnerRadius > 0f && layer.InnerRadius < reach * 0.5f )
				h.MinDistance = layer.InnerRadius;
			if ( layer.Falloff is not null )
			{
				var close = MathF.Max( layer.FalloffAt( 0f ), 0.001f );
				var frames = new Curve.Frame[17];
				for ( var i = 0; i <= 16; i++ )
					frames[i] = new Curve.Frame( i / 16f, Math.Clamp( layer.FalloffAt( reach * i / 16f ) / close, 0f, 1f ) );
				h.Falloff = new Curve( frames );
			}
		}
		else
		{
			h.Distance = 4200f;
		}
	}

	/// <summary>Updates live looping low-ammo / <c>AmmoClipPct</c>-driven Miles voices as bullets leave the magazine.</summary>
	public static void UpdateAmmoClipPct( List<SoundHandle> handles, float ammoClipPct )
	{
		if ( handles is null || handles.Count == 0 ) return;
		lock ( DynamicAmmoVoices )
		{
			if ( DynamicAmmoVoices.Count == 0 ) return;
			for ( var i = 0; i < handles.Count; i++ )
			{
				var h = handles[i];
				if ( !h.IsValid() )
				{
					DynamicAmmoVoices.Remove( h );
					continue;
				}
				if ( DynamicAmmoVoices.TryGetValue( h, out var info ) )
				{
					var g = info.Layer.EvaluateLinearGain( ammoClipPct, randomize: false ) * info.BaseScale;
					h.Volume = Math.Clamp( g, 0f, 2f );
					h.Pitch = Math.Clamp( info.BasePitch * info.Layer.EvaluatePitch( ammoClipPct, randomize: false ), 0.25f, 3.0f );
				}
			}

			// Opportunistically prune finished handles
			if ( DynamicAmmoVoices.Count > 32 )
			{
				var dead = new List<SoundHandle>();
				foreach ( var kv in DynamicAmmoVoices )
					if ( !kv.Key.IsValid() || kv.Key.Finished ) dead.Add( kv.Key );
				foreach ( var d in dead ) DynamicAmmoVoices.Remove( d );
			}
		}
	}

	/// <summary>Warms the worker-thread decode cache for core, environmental tail, and low-ammo sources used by the given Miles events.</summary>
	public static void Preload( IEnumerable<string> events )
	{
		if ( Bank is not { } bank || Application.IsDedicatedServer ) return;
		foreach ( var evt in events )
		{
			if ( string.IsNullOrEmpty( evt ) ) continue;
			var tailPreloaded = 0;
			foreach ( var layer in bank.GetEventLayers( evt ) )
			{
				if ( layer.IsTail )
				{
					if ( tailPreloaded >= 2 ) continue;
					tailPreloaded++;
				}
				foreach ( var src in layer.Sources )
					DecodeAsync( bank, src );
			}
		}
	}

	/// <summary>Plays core + environmental + magazine-checked low-ammo layers of a Miles event attached to <paramref name="from"/>.</summary>
	public static List<SoundHandle> Play( string eventName, GameObject from, bool world, float volume = 1f, float pitch = 1f, bool loop = false, Func<bool> stillActive = null, float ammoClipPct = 100f, float seekSeconds = 0f )
	{
		var handles = new List<SoundHandle>();
		if ( string.IsNullOrEmpty( eventName ) || Bank is not { } bank || Application.IsDedicatedServer || !from.IsValid() )
			return handles;

		var allLayers = bank.GetEventLayers( eventName );
		if ( allLayers.Length == 0 )
			return handles;

		var indoors = IsIndoors( from.Scene, from.WorldPosition );
		var layers = SelectPlaybackLayers( allLayers, indoors, loop, ammoClipPct );
		var hasCore = layers.Any( l => !l.IsTail && !l.IsLowAmmo );

		// Compute authored linear gains while preserving Miles relative layer balance without hard-clipping.
		var rawGains = new float[layers.Count];
		var coreSum = 0f;
		for ( var i = 0; i < layers.Count; i++ )
		{
			var l = layers[i];
			var g = l.EvaluateLinearGain( ammoClipPct, randomize: true );
			if ( l.IsTail && hasCore )
				g *= 0.45f;
			rawGains[i] = g;
			if ( !l.IsTail && !l.IsLowAmmo )
				coreSum += g;
		}
		var normScale = coreSum > 1.5f ? 1.35f / coreSum : 1f;

		for ( var i = 0; i < layers.Count; i++ )
		{
			var layer = layers[i];
			if ( layer.Sources.Length == 0 ) continue;
			var layerVol = volume * rawGains[i] * normScale;
			if ( !loop && layerVol <= 0.001f ) continue;
			var layerPitch = Math.Clamp( pitch * layer.EvaluatePitch( ammoClipPct, randomize: true ), 0.25f, 3.0f );
			var src = layer.Sources[Random.Shared.Next( layer.Sources.Length )];
			var layerLoop = loop && !layer.IsOneShotSubLayer;
			var rawOffsetMs = MathF.Max( seekSeconds * 1000f, layer.StartOffsetMs );
			var offsetMs = rawOffsetMs >= 10f ? (int)MathF.Round( rawOffsetMs / 10f ) * 10 : 0;
			var fadeInMs = layer.FadeInMs >= 1f ? (int)MathF.Round( layer.FadeInMs ) : 0;
			var task = DecodeAsync( bank, src );
			if ( layer.DelayMs >= 15f )
			{
				PlayDelayed( task, layer, src, layerVol, layerPitch, layerLoop, offsetMs, fadeInMs, layer.DelayMs * 0.001f );
			}
			else if ( task is { IsCompletedSuccessfully: true, Result: { Frames: > 0 } pcm } )
			{
				if ( Start( layer, src, pcm, layerVol, layerPitch, layerLoop, offsetMs, fadeInMs ) is { } h )
					handles.Add( h );
			}
			else if ( !task.IsCompleted )
			{
				PlayWhenReady( task, layer, src, layerVol, layerPitch, layerLoop, offsetMs, fadeInMs );
			}
		}

		return handles;

		async void PlayDelayed( Task<BinkAudio.Pcm?> task, ApexMilesBank.EventLayer layer, string src, float lv, float lp, bool ll, int offMs, int fiMs, float delaySec )
		{
			await GameTask.DelaySeconds( delaySec );
			if ( stillActive?.Invoke() == false || !from.IsValid() ) return;
			if ( task is { IsCompletedSuccessfully: true, Result: { Frames: > 0 } ready } )
			{
				if ( Start( layer, src, ready, lv, lp, ll, offMs, fiMs ) is { } h )
					handles.Add( h );
			}
			else if ( !task.IsCompleted )
			{
				PlayWhenReady( task, layer, src, lv, lp, ll, offMs, fiMs );
			}
		}

		async void PlayWhenReady( Task<BinkAudio.Pcm?> task, ApexMilesBank.EventLayer layer, string src, float lv, float lp, bool ll, int offMs, int fiMs )
		{
			var deadline = RealTime.Now + 0.75f;
			while ( !task.IsCompleted && RealTime.Now < deadline )
				await GameTask.DelaySeconds( 0.015f );
			if ( task is { IsCompletedSuccessfully: true, Result: { Frames: > 0 } pcm } && from.IsValid() )
			{
				if ( Start( layer, src, pcm, lv, lp, ll, offMs, fiMs ) is { } h )
					handles.Add( h );
			}
		}

		SoundHandle Start( ApexMilesBank.EventLayer layer, string src, BinkAudio.Pcm pcm, float lv, float lp, bool ll, int offMs, int fiMs )
		{
			if ( stillActive?.Invoke() == false ) return null;
			// Skip one-shot sub-layers (e.g. Devotion trigger/startup) if we already seeked past their full length.
			var durMs = pcm.Frames * 1000f / Math.Max( 1, pcm.SampleRate );
			if ( !ll && offMs > 0 && offMs >= durMs - 25f )
				return null;
			var file = GetSoundFile( src, pcm, ll, world, offMs, fiMs );
			var h = Sound.PlayFile( file, Math.Clamp( lv, 0f, 2f ), lp );
			if ( !h.IsValid() ) return null;
			h.Parent = from;
			h.FollowParent = true;
			h.LocalTransform = Transform.Zero;
			if ( !world )
			{
				h.SpacialBlend = 0;
				h.DistanceAttenuation = false;
			}
			else
			{
				ApplyDistanceFalloff( h, layer );
			}

			if ( ll && (layer.IsLowAmmo || layer.VolumeDb.UsesController( "AmmoClipPct" ) || layer.PitchSemitones.UsesController( "AmmoClipPct" )) )
			{
				lock ( DynamicAmmoVoices )
					DynamicAmmoVoices[h] = (layer, volume * normScale, pitch);
			}
			return h;
		}
	}

	/// <summary>Plays a one-shot 3D world Miles event at a fixed world position with authored Miles gain, pitch, distance falloff, and zero first-play drops.</summary>
	public static void PlayAt( string eventName, Vector3 position, float volume = 1f, float pitch = 1f, float ammoClipPct = 100f )
	{
		if ( string.IsNullOrEmpty( eventName ) || Bank is not { } bank || Application.IsDedicatedServer )
			return;

		var allLayers = bank.GetEventLayers( eventName );
		if ( allLayers.Length == 0 ) return;

		var indoors = IsIndoors( Game.ActiveScene, position );
		var layers = SelectPlaybackLayers( allLayers, indoors, loop: false, ammoClipPct );
		var hasCore = layers.Any( l => !l.IsTail && !l.IsLowAmmo );

		var rawGains = new float[layers.Count];
		var coreSum = 0f;
		for ( var i = 0; i < layers.Count; i++ )
		{
			var l = layers[i];
			var g = l.EvaluateLinearGain( ammoClipPct, randomize: true );
			if ( l.IsTail && hasCore )
				g *= 0.45f;
			rawGains[i] = g;
			if ( !l.IsTail && !l.IsLowAmmo )
				coreSum += g;
		}
		var normScale = coreSum > 1.5f ? 1.35f / coreSum : 1f;

		for ( var i = 0; i < layers.Count; i++ )
		{
			var layer = layers[i];
			if ( layer.Sources.Length == 0 ) continue;
			var layerVol = volume * rawGains[i] * normScale;
			if ( layerVol <= 0.001f ) continue;
			var layerPitch = Math.Clamp( pitch * layer.EvaluatePitch( ammoClipPct, randomize: true ), 0.25f, 3.0f );
			var src = layer.Sources[Random.Shared.Next( layer.Sources.Length )];
			var task = DecodeAsync( bank, src );
			if ( task is { IsCompletedSuccessfully: true, Result: { Frames: > 0 } pcm } )
			{
				StartAt( layer, src, pcm, layerVol, layerPitch );
			}
			else if ( !task.IsCompleted )
			{
				PlayAtWhenReady( task, layer, src, layerVol, layerPitch );
			}
		}

		async void PlayAtWhenReady( Task<BinkAudio.Pcm?> task, ApexMilesBank.EventLayer layer, string src, float lv, float lp )
		{
			var deadline = RealTime.Now + 0.75f;
			while ( !task.IsCompleted && RealTime.Now < deadline )
				await GameTask.DelaySeconds( 0.015f );
			if ( task is { IsCompletedSuccessfully: true, Result: { Frames: > 0 } pcm } )
				StartAt( layer, src, pcm, lv, lp );
		}

		void StartAt( ApexMilesBank.EventLayer layer, string src, BinkAudio.Pcm pcm, float lv, float lp )
		{
			var h = Sound.PlayFile( GetSoundFile( src, pcm, false, true ), Math.Clamp( lv, 0f, 2f ), lp );
			if ( !h.IsValid() ) return;
			h.Position = position;
			ApplyDistanceFalloff( h, layer );
		}
	}

	internal static SoundFile GetSoundFile( string source, BinkAudio.Pcm pcm, bool loop, bool mono, int startOffsetMs = 0, int fadeInMs = 0 )
	{
		var startFrame = startOffsetMs > 0
			? Math.Clamp( (int)(startOffsetMs * 0.001 * pcm.SampleRate), 0, Math.Max( 0, pcm.Frames - 64 ) )
			: 0;
		var keyOffsetMs = startFrame > 0 ? startOffsetMs : 0;
		lock ( Files )
		{
			if ( Files.TryGetValue( (source, loop, mono, keyOffsetMs), out var existing ) && existing.IsValid() )
				return existing;
		}

		var outFrames = Math.Max( 1, pcm.Frames - startFrame );
		var rampMs = loop ? 0 : Math.Max( fadeInMs, startFrame > 0 ? 8 : 0 );
		var rampFrames = rampMs > 0 ? Math.Min( outFrames / 4, (int)(rampMs * 0.001 * pcm.SampleRate) ) : 0;
		var channels = mono ? 1 : Math.Min( pcm.Channels, 2 );
		byte[] bytes;
		if ( startFrame == 0 && rampFrames == 0 && EncodedPcm.TryRemove( (source, mono), out var cachedBytes ) )
		{
			bytes = cachedBytes;
		}
		else
		{
			bytes = new byte[outFrames * channels * 2];
			for ( var i = 0; i < outFrames; i++ )
			{
				var (l, r) = ApexSounds.Stereo( pcm, startFrame + i );
				if ( i < rampFrames )
				{
					var env = (i + 1f) / rampFrames;
					l *= env;
					r *= env;
				}
				if ( channels == 1 )
				{
					var s = (short)Math.Clamp( (int)MathF.Round( pcm.Channels == 1 ? l : (l + r) * 0.5f ), short.MinValue, short.MaxValue );
					BinaryPrimitives.WriteInt16LittleEndian( bytes.AsSpan( i * 2 ), s );
				}
				else
				{
					BinaryPrimitives.WriteInt16LittleEndian( bytes.AsSpan( i * 4 ), (short)Math.Clamp( (int)MathF.Round( l ), short.MinValue, short.MaxValue ) );
					BinaryPrimitives.WriteInt16LittleEndian( bytes.AsSpan( i * 4 + 2 ), (short)Math.Clamp( (int)MathF.Round( r ), short.MinValue, short.MaxValue ) );
				}
			}
		}

		var file = SoundFile.FromPcm(
			$"r5miles/{source}{(keyOffsetMs > 0 ? $".o{keyOffsetMs}" : "")}{(loop ? ".loop" : "")}{(mono ? ".mono" : "")}.vsnd",
			bytes,
			new SoundFile.PcmOptions { Channels = channels, Rate = (uint)pcm.SampleRate, Bits = 16, Loop = loop } );

		lock ( Files )
		{
			Files[(source, loop, mono, keyOffsetMs)] = file;
		}
		return file;
	}
}
