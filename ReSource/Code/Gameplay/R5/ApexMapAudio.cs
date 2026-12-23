using System;
using System.Collections.Concurrent;

namespace Respawn.R5;

internal sealed class ApexSoundscapeVolumeData
{
	public string PlayEvent;
	public int Priority;
	public bool IsAdditive;
	public float BlendWeight = 1f;
	public float FadeDist;
	public float FadeTimeScale = 1f;
	public Vector3 Origin;
	public Rotation InvRotation = Rotation.Identity;
	public BBox[] LocalHulls = [];
	public BBox WorldBounds;
	public float VolumeEstimate;
	public bool IsGlobalFallback;
	public float[] FloorHeights;
	public float FloorOcclusionBase;
	public float FloorOcclusionStep;
	public bool ListenerRoofAboveOnly;

	/// <summary>
	/// Computes floor-based occlusion attenuation (0.35..1.0) for an emitter at <paramref name="emitterPos"/>
	/// when the listener is inside a multi-floor indoor soundscape with linked <c>soundscape_floor</c> elevations.
	/// </summary>
	public float ComputeFloorAttenuation( Vector3 listenerPos, Vector3 emitterPos )
	{
		if ( FloorOcclusionBase <= 0.1f && FloorOcclusionStep <= 0.1f )
			return 1f;
		// If the emitter is inside the same soundscape hull on roughly the same floor, keep full clarity.
		var emInside = EvaluateWeight( emitterPos ) > 0.001f;
		if ( FloorHeights is { Length: > 0 } floors )
		{
			var listenerFloor = CountFloorsBelow( floors, listenerPos.z );
			var emitterFloor = CountFloorsBelow( floors, emitterPos.z );
			var floorDiff = Math.Abs( listenerFloor - emitterFloor );
			if ( emInside && floorDiff == 0 )
				return 1f;
			var occ = Math.Clamp( (emInside ? 0f : FloorOcclusionBase) + floorDiff * FloorOcclusionStep, 0f, 80f );
			return Math.Clamp( 1f - occ * 0.008f, 0.32f, 1f );
		}
		if ( emInside )
			return 1f;
		var baseOcc = Math.Clamp( FloorOcclusionBase, 0f, 75f );
		return Math.Clamp( 1f - baseOcc * 0.0075f, 0.38f, 1f );
	}

	private static int CountFloorsBelow( float[] sortedFloors, float z )
	{
		var count = 0;
		for ( var i = 0; i < sortedFloors.Length; i++ )
			if ( z >= sortedFloors[i] - 12f ) count++;
		return count;
	}

	public float EvaluateWeight( Vector3 worldPos )
	{
		var pad = MathF.Max( FadeDist, 0f );
		if ( worldPos.x < WorldBounds.Mins.x - pad || worldPos.x > WorldBounds.Maxs.x + pad
			|| worldPos.y < WorldBounds.Mins.y - pad || worldPos.y > WorldBounds.Maxs.y + pad
			|| worldPos.z < WorldBounds.Mins.z - pad || worldPos.z > WorldBounds.Maxs.z + pad )
			return 0f;

		var local = InvRotation * (worldPos - Origin);
		var minDistSq = float.MaxValue;
		for ( var i = 0; i < LocalHulls.Length; i++ )
		{
			var b = LocalHulls[i];
			var dx = local.x < b.Mins.x ? b.Mins.x - local.x : (local.x > b.Maxs.x ? local.x - b.Maxs.x : 0f);
			var dy = local.y < b.Mins.y ? b.Mins.y - local.y : (local.y > b.Maxs.y ? local.y - b.Maxs.y : 0f);
			var dz = local.z < b.Mins.z ? b.Mins.z - local.z : (local.z > b.Maxs.z ? local.z - b.Maxs.z : 0f);
			var dSq = dx * dx + dy * dy + dz * dz;
			if ( dSq <= 0f )
				return BlendWeight;
			if ( dSq < minDistSq )
				minDistSq = dSq;
		}

		if ( FadeDist > 1f && minDistSq < FadeDist * FadeDist )
			return BlendWeight * (1f - MathF.Sqrt( minDistSq ) / FadeDist);

		return 0f;
	}
}

internal sealed class ApexAmbientEmitterData
{
	public string SoundName;
	public Vector3 Origin;
	public Vector3[] SegStarts;
	public Vector3[] SegEnds;
	public BBox WorldBounds;
	public float RadiusOverride;
	public float CachedReach = -1f;

	public bool HasPolyline => SegStarts is { Length: > 0 };

	public float BoxDistSq( Vector3 p )
	{
		var dx = p.x < WorldBounds.Mins.x ? WorldBounds.Mins.x - p.x : (p.x > WorldBounds.Maxs.x ? p.x - WorldBounds.Maxs.x : 0f);
		var dy = p.y < WorldBounds.Mins.y ? WorldBounds.Mins.y - p.y : (p.y > WorldBounds.Maxs.y ? p.y - WorldBounds.Maxs.y : 0f);
		var dz = p.z < WorldBounds.Mins.z ? WorldBounds.Mins.z - p.z : (p.z > WorldBounds.Maxs.z ? p.z - WorldBounds.Maxs.z : 0f);
		return dx * dx + dy * dy + dz * dz;
	}

	public Vector3 ClosestPoint( Vector3 p, out float distSq )
	{
		if ( !HasPolyline )
		{
			distSq = (p - Origin).LengthSquared;
			return Origin;
		}

		var bestPt = Origin;
		var bestSq = float.MaxValue;
		var starts = SegStarts;
		var ends = SegEnds;
		for ( var i = 0; i < starts.Length; i++ )
		{
			var a = starts[i];
			var ab = ends[i] - a;
			var lenSq = ab.LengthSquared;
			var pt = lenSq > 1e-4f
				? a + ab * Math.Clamp( Vector3.Dot( p - a, ab ) / lenSq, 0f, 1f )
				: a;
			var dSq = (p - pt).LengthSquared;
			if ( dSq < bestSq )
			{
				bestSq = dSq;
				bestPt = pt;
			}
		}
		distSq = bestSq;
		return bestPt;
	}
}

internal sealed class ApexMapAudioData
{
	public List<ApexSoundscapeVolumeData> Soundscapes { get; } = [];
	public List<ApexAmbientEmitterData> Emitters { get; } = [];
	public ApexSoundscapeVolumeData GlobalFallback { get; set; }
}

internal static class ApexMapAudioRegistry
{
	private static readonly ConcurrentDictionary<string, ApexMapAudioData> _maps = new( StringComparer.OrdinalIgnoreCase );

	public static void Set( string mapName, ApexMapAudioData data )
	{
		if ( string.IsNullOrEmpty( mapName ) )
			return;
		foreach ( var key in _maps.Keys )
		{
			if ( !string.Equals( key, mapName, StringComparison.OrdinalIgnoreCase ) )
				_maps.TryRemove( key, out _ );
		}
		_maps[mapName] = data;
	}

	public static void ClearAll() => _maps.Clear();

	public static bool TryGet( string mapName, out ApexMapAudioData data )
	{
		if ( !string.IsNullOrEmpty( mapName ) && _maps.TryGetValue( mapName, out data ) )
			return true;
		data = null;
		return false;
	}
}

/// <summary>
/// Drives Apex Legends map ambient audio from BSP <c>trigger_soundscape</c> volumes and <c>ambient_generic</c>
/// point/polyline emitters. Lazily decodes Miles v50 sound beds and repeating environmental stings on worker threads
/// as the player enters zones or approaches emitters, smoothly crossfading soundscapes and tracking polyline emitters
/// (rivers, coastlines, cliff edge winds) along their closest segment to the listener.
/// </summary>
[Title( "Apex Map Audio" ), Category( "Respawn" ), Hide]
public sealed class ApexMapAudio : Component
{
	[Property] public string MapName { get; set; }

	[ConVar( "apex_map_audio_volume", Help = "Master volume for Apex Legends map soundscapes and ambient emitters (0.0 - 1.0, default 0.20)." )]
	public static float MapAudioVolume { get; set; } = 0.20f;

	public static float EffectiveVolume => Math.Clamp( MapAudioVolume, 0f, 1f );

	private const int MaxActiveEmitters = 12;
	private const int MaxAdditiveSoundscapes = 3;
	private const float SoundscapeMixScale = 0.55f;
	private const float EmitterMixScale = 0.65f;

	private sealed class LayerVoice
	{
		public ApexMilesBank.EventLayer Layer;
		public bool IsLoop;
		public string Source;
		public Task<BinkAudio.Pcm?> DecodeTask;
		public SoundHandle Handle;
		public float BaseGain;
		public float Pitch;
		public float NextStingTime;
		public bool Started;
	}

	private sealed class ActiveSoundscape
	{
		public string EventName;
		public float TargetWeight;
		public float CurrentWeight;
		public float FadeInSeconds = 1.5f;
		public float FadeOutSeconds = 2.0f;
		public List<LayerVoice> Voices = [];
	}

	private sealed class ActiveEmitter
	{
		public ApexAmbientEmitterData Data;
		public Vector3 WorldPos;
		public float TargetWeight;
		public float CurrentWeight;
		public List<LayerVoice> Voices = [];
	}

	private ApexMapAudioData _data;
	private ApexSoundscapeVolumeData _activeMixVolume;
	private readonly Dictionary<string, ActiveSoundscape> _soundscapes = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<ApexAmbientEmitterData, ActiveEmitter> _emitters = [];
	private readonly List<(ApexAmbientEmitterData Data, Vector3 Pos, float Score)> _emitterCandidates = [];
	private TimeSince _sinceSoundscapeEval = 10f;
	private TimeSince _sinceEmitterEval = 10f;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		_sinceSoundscapeEval = 10f;
		_sinceEmitterEval = 10f;
	}

	protected override void OnDisabled()
	{
		StopAll();
		base.OnDisabled();
	}

	protected override void OnDestroy()
	{
		StopAll();
		base.OnDestroy();
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || Application.IsHeadless )
			return;

		var bank = ApexMilesPlayer.Bank;
		if ( bank is null )
			return;

		if ( _data is null && !ApexMapAudioRegistry.TryGet( MapName, out _data ) )
			return;

		var cam = Scene?.Camera;
		if ( !cam.IsValid() )
			return;

		var listenerPos = cam.WorldPosition;
		var dt = Math.Clamp( Time.Delta, 0f, 0.1f );
		var now = RealTime.Now;

		if ( _sinceSoundscapeEval >= 0.15f )
		{
			_sinceSoundscapeEval = 0f;
			EvaluateSoundscapes( bank, listenerPos, now );
		}

		if ( _sinceEmitterEval >= 0.25f )
		{
			_sinceEmitterEval = 0f;
			EvaluateEmitters( bank, listenerPos, now );
		}

		var voiceUploads = 0;
		TickSoundscapes( bank, dt, now, ref voiceUploads );
		TickEmitters( bank, listenerPos, dt, now, ref voiceUploads );
	}

	private void EvaluateSoundscapes( ApexMilesBank bank, Vector3 listenerPos, float now )
	{
		ApexSoundscapeVolumeData bestMix = null;
		var bestMixWeight = 0f;
		List<(ApexSoundscapeVolumeData Vol, float Weight)> activeAdd = null;

		var list = _data.Soundscapes;
		for ( var i = 0; i < list.Count; i++ )
		{
			var v = list[i];
			var w = v.EvaluateWeight( listenerPos );
			if ( w <= 0.001f )
				continue;

			if ( v.IsAdditive )
			{
				activeAdd ??= [];
				activeAdd.Add( (v, w) );
			}
			else if ( bestMix is null
				|| v.Priority > bestMix.Priority
				|| (v.Priority == bestMix.Priority && (w > bestMixWeight + 0.05f || (MathF.Abs( w - bestMixWeight ) <= 0.05f && v.VolumeEstimate < bestMix.VolumeEstimate))) )
			{
				bestMix = v;
				bestMixWeight = w;
			}
		}

		if ( bestMix is null && _data.GlobalFallback is { } fb )
		{
			bestMix = fb;
			bestMixWeight = fb.BlendWeight;
		}
		_activeMixVolume = bestMix;

		// Mark all current soundscapes as fading out unless refreshed below.
		foreach ( var sc in _soundscapes.Values )
			sc.TargetWeight = 0f;

		if ( bestMix is not null )
			ActivateSoundscape( bank, bestMix, bestMixWeight, now );

		if ( activeAdd is not null )
		{
			activeAdd.Sort( static ( a, b ) => b.Vol.Priority.CompareTo( a.Vol.Priority ) );
			var count = Math.Min( activeAdd.Count, MaxAdditiveSoundscapes );
			for ( var i = 0; i < count; i++ )
				ActivateSoundscape( bank, activeAdd[i].Vol, activeAdd[i].Weight, now );
		}
	}

	private void ActivateSoundscape( ApexMilesBank bank, ApexSoundscapeVolumeData vol, float weight, float now )
	{
		if ( !_soundscapes.TryGetValue( vol.PlayEvent, out var sc ) )
		{
			var layers = bank.GetEventLayers( vol.PlayEvent );
			if ( layers.Length == 0 )
				return;

			var scale = Math.Clamp( vol.FadeTimeScale, 0.25f, 4f );
			var fadeIn = 1.5f;
			var fadeOut = 2.0f;
			var voices = BuildVoices( bank, layers, isSoundscape: true, now, ref fadeIn, ref fadeOut );
			if ( voices.Count == 0 )
				return;

			sc = new ActiveSoundscape
			{
				EventName = vol.PlayEvent,
				FadeInSeconds = Math.Clamp( fadeIn * scale, 0.3f, 4.5f ),
				FadeOutSeconds = Math.Clamp( fadeOut * scale, 0.4f, 5.0f ),
				Voices = voices,
			};
			_soundscapes[vol.PlayEvent] = sc;
		}

		if ( weight > sc.TargetWeight )
			sc.TargetWeight = weight;
	}

	private void EvaluateEmitters( ApexMilesBank bank, Vector3 listenerPos, float now )
	{
		_emitterCandidates.Clear();
		var list = _data.Emitters;
		for ( var i = 0; i < list.Count; i++ )
		{
			var em = list[i];
			var reach = em.CachedReach;
			if ( reach < 0f )
			{
				reach = ResolveEmitterReach( bank, em );
				em.CachedReach = reach;
			}
			if ( reach <= 0f )
				continue;

			var maxDist = reach * 1.1f;
			if ( em.BoxDistSq( listenerPos ) > maxDist * maxDist )
				continue;

			var pt = em.ClosestPoint( listenerPos, out var distSq );
			if ( distSq > maxDist * maxDist )
				continue;

			var score = MathF.Sqrt( distSq ) / reach;
			_emitterCandidates.Add( (em, pt, score) );
		}

		if ( _emitterCandidates.Count > 1 )
			_emitterCandidates.Sort( static ( a, b ) => a.Score.CompareTo( b.Score ) );

		foreach ( var active in _emitters.Values )
			active.TargetWeight = 0f;

		var chosen = 0;
		for ( var i = 0; i < _emitterCandidates.Count && chosen < MaxActiveEmitters; i++ )
		{
			var (em, pt, score) = _emitterCandidates[i];

			// Avoid stacking duplicate identical emitters right on top of each other.
			var duplicate = false;
			foreach ( var other in _emitters.Values )
			{
				if ( other.TargetWeight > 0f && other.Data != em
					&& string.Equals( other.Data.SoundName, em.SoundName, StringComparison.OrdinalIgnoreCase )
					&& (other.WorldPos - pt).LengthSquared < 140f * 140f )
				{
					duplicate = true;
					break;
				}
			}
			if ( duplicate )
				continue;

			var edgeFade = score > 0.92f ? Math.Clamp( (1.1f - score) / 0.18f, 0f, 1f ) : 1f;
			if ( !_emitters.TryGetValue( em, out var act ) )
			{
				var layers = bank.GetEventLayers( em.SoundName );
				if ( layers.Length == 0 )
					continue;

				var fi = 0.4f;
				var fo = 0.6f;
				var voices = BuildVoices( bank, layers, isSoundscape: false, now, ref fi, ref fo );
				if ( voices.Count == 0 )
					continue;

				act = new ActiveEmitter
				{
					Data = em,
					WorldPos = pt,
					Voices = voices,
				};
				_emitters[em] = act;
			}

			act.WorldPos = pt;
			act.TargetWeight = edgeFade;
			chosen++;
		}
	}

	private static float ResolveEmitterReach( ApexMilesBank bank, ApexAmbientEmitterData em )
	{
		if ( em.RadiusOverride > 50f )
			return Math.Clamp( em.RadiusOverride, 200f, 5000f );

		var layers = bank.GetEventLayers( em.SoundName );
		if ( layers.Length == 0 )
			return 0f;

		var maxReach = 0f;
		for ( var i = 0; i < layers.Length; i++ )
		{
			var r = layers[i].ComputeReachDistance();
			if ( r > maxReach )
				maxReach = r;
		}
		return maxReach > 50f ? Math.Clamp( maxReach, 250f, 4500f ) : 1200f;
	}

	private static List<LayerVoice> BuildVoices( ApexMilesBank bank, ApexMilesBank.EventLayer[] layers, bool isSoundscape, float now, ref float fadeInSec, ref float fadeOutSec )
	{
		var voices = new List<LayerVoice>( layers.Length );
		for ( var i = 0; i < layers.Length; i++ )
		{
			var l = layers[i];
			if ( l.Sources.Length == 0 )
				continue;

			var gain = l.EvaluateLinearGain( 100f, randomize: false );
			if ( gain <= 0.001f )
				continue;

			if ( l.FadeInMs >= 50f )
				fadeInSec = l.FadeInMs * 0.001f;
			if ( l.FadeOutMs >= 50f )
				fadeOutSec = l.FadeOutMs * 0.001f;

			// Soundscape beds and _LP emitters default to continuous loops unless Miles marks them as repeating stings.
			var isRepeating = l.IsRepeating;
			var isLoop = !isRepeating && (l.IsLooping || isSoundscape || (l.Sources.Length == 1 && l.Sources[0].Contains( "_LP", StringComparison.OrdinalIgnoreCase )));
			if ( !isLoop && !isRepeating )
			{
				// Multi-variant emitter without explicit repeat flag: treat as gentle periodic sting.
				if ( l.Sources.Length >= 2 )
					isRepeating = true;
				else
					isLoop = true;
			}

			var src = l.Sources[Random.Shared.Next( l.Sources.Length )];
			var v = new LayerVoice
			{
				Layer = l,
				IsLoop = isLoop,
				Source = src,
				BaseGain = gain,
				Pitch = Math.Clamp( l.EvaluatePitch( 100f, randomize: true ), 0.5f, 2.0f ),
				DecodeTask = isLoop ? ApexMilesPlayer.DecodeAsync( bank, src, preEncodeMono: !isSoundscape, preEncodeStereo: isSoundscape ) : null,
				NextStingTime = isRepeating ? now + ComputeStingInterval( l, initial: true ) : 0f,
			};
			voices.Add( v );
		}
		return voices;
	}

	private static float ComputeStingInterval( ApexMilesBank.EventLayer layer, bool initial )
	{
		var baseMs = layer.RepeatDelayMs.Evaluate( null, 0f, 60000f, randomize: true );
		var jitterMs = layer.RepeatJitterMs.Evaluate( null, -30000f, 30000f, randomize: true );
		var totalSec = (baseMs + jitterMs) * 0.001f;
		if ( totalSec < 1.5f )
			totalSec = 4.0f + (float)Random.Shared.NextDouble() * 6.0f;
		return initial ? (float)Random.Shared.NextDouble() * MathF.Min( totalSec, 6.0f ) + 0.5f : totalSec;
	}

	private void TickSoundscapes( ApexMilesBank bank, float dt, float now, ref int voiceUploads )
	{
		if ( _soundscapes.Count == 0 )
			return;

		List<string> toRemove = null;
		foreach ( var (key, sc) in _soundscapes )
		{
			if ( sc.CurrentWeight < sc.TargetWeight )
				sc.CurrentWeight = MathF.Min( sc.TargetWeight, sc.CurrentWeight + dt / MathF.Max( 0.1f, sc.FadeInSeconds ) );
			else if ( sc.CurrentWeight > sc.TargetWeight )
				sc.CurrentWeight = MathF.Max( sc.TargetWeight, sc.CurrentWeight - dt / MathF.Max( 0.1f, sc.FadeOutSeconds ) );

			if ( sc.TargetWeight <= 0.001f && sc.CurrentWeight <= 0.001f )
			{
				StopVoices( sc.Voices );
				toRemove ??= [];
				toRemove.Add( key );
				continue;
			}

			var masterVol = EffectiveVolume;
			for ( var i = 0; i < sc.Voices.Count; i++ )
			{
				var v = sc.Voices[i];
				var targetVol = Math.Clamp( v.BaseGain * sc.CurrentWeight * SoundscapeMixScale * masterVol, 0f, 2.5f );

				if ( v.IsLoop )
				{
					if ( !v.Started && v.DecodeTask is { IsCompletedSuccessfully: true, Result: { Frames: > 0 } pcm } )
					{
						if ( voiceUploads >= 1 )
							continue;
						voiceUploads++;
						var file = ApexMilesPlayer.GetSoundFile( v.Source, pcm, loop: true, mono: false );
						var h = Sound.PlayFile( file, targetVol, v.Pitch );
						if ( h.IsValid() )
						{
							h.ListenLocal = true;
							h.SpacialBlend = 0f;
							h.DistanceAttenuation = false;
							if ( v.Layer.RandomStartOffset && pcm.SampleRate > 0 )
							{
								var dur = pcm.Frames / (float)pcm.SampleRate;
								if ( dur > 2f )
									h.Time = (float)Random.Shared.NextDouble() * (dur * 0.85f);
							}
							v.Handle = h;
						}
						v.Started = true;
					}
					else if ( v.Handle.IsValid() )
					{
						v.Handle.Volume = targetVol;
					}
				}
				else if ( masterVol > 0.001f && sc.CurrentWeight > 0.25f && now >= v.NextStingTime )
				{
					if ( v.DecodeTask is null )
					{
						v.Source = v.Layer.Sources[Random.Shared.Next( v.Layer.Sources.Length )];
						v.DecodeTask = ApexMilesPlayer.DecodeAsync( bank, v.Source, preEncodeStereo: true );
					}
					else if ( v.DecodeTask.IsCompleted )
					{
						if ( voiceUploads >= 1 )
							continue;
						if ( v.DecodeTask is { IsCompletedSuccessfully: true, Result: { Frames: > 0 } pcm } )
						{
							voiceUploads++;
							var file = ApexMilesPlayer.GetSoundFile( v.Source, pcm, loop: false, mono: false );
							var pitch = Math.Clamp( v.Layer.EvaluatePitch( 100f, randomize: true ), 0.5f, 2.0f );
							var h = Sound.PlayFile( file, targetVol, pitch );
							if ( h.IsValid() )
							{
								h.ListenLocal = true;
								h.SpacialBlend = 0f;
								h.DistanceAttenuation = false;
								v.Handle = h;
							}
							var dur = pcm.Frames / (float)Math.Max( 1, pcm.SampleRate );
							v.NextStingTime = now + dur + ComputeStingInterval( v.Layer, initial: false );
						}
						else
						{
							v.NextStingTime = now + ComputeStingInterval( v.Layer, initial: false );
						}
						v.DecodeTask = null;
					}
				}
			}
		}

		if ( toRemove is not null )
		{
			for ( var i = 0; i < toRemove.Count; i++ )
				_soundscapes.Remove( toRemove[i] );
		}
	}

	private void TickEmitters( ApexMilesBank bank, Vector3 listenerPos, float dt, float now, ref int voiceUploads )
	{
		if ( _emitters.Count == 0 )
			return;

		List<ApexAmbientEmitterData> toRemove = null;
		foreach ( var (key, em) in _emitters )
		{
			if ( em.CurrentWeight < em.TargetWeight )
				em.CurrentWeight = MathF.Min( em.TargetWeight, em.CurrentWeight + dt / 0.45f );
			else if ( em.CurrentWeight > em.TargetWeight )
				em.CurrentWeight = MathF.Max( em.TargetWeight, em.CurrentWeight - dt / 0.65f );

			if ( em.TargetWeight <= 0.001f && em.CurrentWeight <= 0.001f )
			{
				StopVoices( em.Voices );
				toRemove ??= [];
				toRemove.Add( key );
				continue;
			}

			// Smoothly track closest point on polyline emitters (rivers, ocean shore, cliff winds) every frame.
			if ( em.Data.HasPolyline )
				em.WorldPos = em.Data.ClosestPoint( listenerPos, out _ );

			var masterVol = EffectiveVolume;
			var floorAtten = _activeMixVolume is { IsGlobalFallback: false } activeVol
				? activeVol.ComputeFloorAttenuation( listenerPos, em.WorldPos )
				: 1f;
			for ( var i = 0; i < em.Voices.Count; i++ )
			{
				var v = em.Voices[i];
				var targetVol = Math.Clamp( v.BaseGain * em.CurrentWeight * EmitterMixScale * masterVol * floorAtten, 0f, 2.0f );

				if ( v.IsLoop )
				{
					if ( !v.Started && v.DecodeTask is { IsCompletedSuccessfully: true, Result: { Frames: > 0 } pcm } )
					{
						if ( voiceUploads >= 1 )
							continue;
						voiceUploads++;
						var file = ApexMilesPlayer.GetSoundFile( v.Source, pcm, loop: true, mono: true );
						var h = Sound.PlayFile( file, targetVol, v.Pitch );
						if ( h.IsValid() )
						{
							h.Position = em.WorldPos;
							ApexMilesPlayer.ApplyDistanceFalloff( h, v.Layer );
							if ( em.Data.RadiusOverride > 50f )
								h.Distance = em.Data.RadiusOverride;
							if ( v.Layer.RandomStartOffset && pcm.SampleRate > 0 )
							{
								var dur = pcm.Frames / (float)pcm.SampleRate;
								if ( dur > 2f )
									h.Time = (float)Random.Shared.NextDouble() * (dur * 0.85f);
							}
							v.Handle = h;
						}
						v.Started = true;
					}
					else if ( v.Handle.IsValid() )
					{
						v.Handle.Volume = targetVol;
						if ( em.Data.HasPolyline )
							v.Handle.Position = em.WorldPos;
					}
				}
				else if ( masterVol > 0.001f && em.CurrentWeight > 0.2f && now >= v.NextStingTime )
				{
					if ( v.DecodeTask is null )
					{
						v.Source = v.Layer.Sources[Random.Shared.Next( v.Layer.Sources.Length )];
						v.DecodeTask = ApexMilesPlayer.DecodeAsync( bank, v.Source, preEncodeMono: true );
					}
					else if ( v.DecodeTask.IsCompleted )
					{
						if ( voiceUploads >= 1 )
							continue;
						if ( v.DecodeTask is { IsCompletedSuccessfully: true, Result: { Frames: > 0 } pcm } )
						{
							voiceUploads++;
							var file = ApexMilesPlayer.GetSoundFile( v.Source, pcm, loop: false, mono: true );
							var pitch = Math.Clamp( v.Layer.EvaluatePitch( 100f, randomize: true ), 0.5f, 2.0f );
							var h = Sound.PlayFile( file, targetVol, pitch );
							if ( h.IsValid() )
							{
								h.Position = em.WorldPos;
								ApexMilesPlayer.ApplyDistanceFalloff( h, v.Layer );
								if ( em.Data.RadiusOverride > 50f )
									h.Distance = em.Data.RadiusOverride;
								v.Handle = h;
							}
							var dur = pcm.Frames / (float)Math.Max( 1, pcm.SampleRate );
							v.NextStingTime = now + dur + ComputeStingInterval( v.Layer, initial: false );
						}
						else
						{
							v.NextStingTime = now + ComputeStingInterval( v.Layer, initial: false );
						}
						v.DecodeTask = null;
					}
				}
			}
		}

		if ( toRemove is not null )
		{
			for ( var i = 0; i < toRemove.Count; i++ )
				_emitters.Remove( toRemove[i] );
		}
	}

	private static void StopVoices( List<LayerVoice> voices )
	{
		for ( var i = 0; i < voices.Count; i++ )
		{
			if ( voices[i].Handle.IsValid() )
				voices[i].Handle.Stop();
			voices[i].Handle = null;
		}
	}

	private void StopAll()
	{
		foreach ( var sc in _soundscapes.Values )
			StopVoices( sc.Voices );
		_soundscapes.Clear();

		foreach ( var em in _emitters.Values )
			StopVoices( em.Voices );
		_emitters.Clear();
	}
}
