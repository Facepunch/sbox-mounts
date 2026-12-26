using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Source1;

/// <summary>
/// Drives Titanfall 2 map ambience from <c>ambient_generic</c> point emitters and <c>trigger_soundscape</c>
/// zones using <see cref="R2.MilesPlayer"/>. Configuration is stored in serialized <see cref="PropertyAttribute"/>
/// payloads so it survives <see cref="SceneFile"/> serialization.
/// </summary>
[Hide]
public sealed class RespawnMapAudio : Component, Component.DontExecuteOnServer
{
	private const float RefreshInterval = 0.25f;
	private const int MaxActiveEmitters = 12;
	private const int MaxStartsPerRefresh = 2;
	private const float HysteresisScale = 1.1f;
	private const float EmitterStopFade = 0.5f;
	private const float SoundscapeStopFade = 1.0f;
	private const float EmitterVolumeScale = 0.7f;
	private const float SoundscapeVolumeScale = 0.6f;
	private const float FailedEmitterRetryCooldown = 30f;
	private const float FailedSoundscapeRetryCooldown = 10f;

	public readonly record struct Emitter( string SoundName, Vector3 Position, float Radius, float Volume );
	public readonly record struct SoundscapeZone( string SoundName, Vector3 Position, float Radius );

	private sealed record SerializedEmitter( string SoundName, float X, float Y, float Z, float Radius, float Volume );
	private sealed record SerializedZone( string SoundName, float X, float Y, float Z, float Radius );

	private sealed class EmitterState
	{
		public Emitter Definition;
		public float PlayDistanceSquared;
		public float StopDistanceSquared;
		public GameObject Anchor;
		public R2.MilesPlayer.Voices Voices;
		public float NextRetryAt;
		public bool Keep;
		public bool CompletedInRange;
		public bool IsPlaying => Anchor.IsValid() && Voices is { IsActive: true };
	}

	private sealed class ZoneState
	{
		public SoundscapeZone Definition;
		public float RadiusSquared;
	}

	[Property, Hide] public string EncodedEmitters { get; set; }
	[Property, Hide] public string EncodedZones { get; set; }

	private readonly List<EmitterState> _emitters = [];
	private readonly List<ZoneState> _zones = [];
	private readonly List<(EmitterState State, float DistanceSquared)> _candidates = [];
	private int _nextStartEmitter;

	private RealTimeSince _sinceRefresh;
	private string _activeSoundscape;
	private R2.MilesPlayer.Voices _soundscapeVoices;
	private float _soundscapeRetryAt;
	private bool _restored;

	internal void Configure( IReadOnlyList<Emitter> emitters, IReadOnlyList<SoundscapeZone> zones )
	{
		StopAll();
		_emitters.Clear();
		_zones.Clear();
		_nextStartEmitter = 0;
		_restored = false;

		var serializedEmitters = new SerializedEmitter[emitters?.Count ?? 0];
		for ( var i = 0; i < serializedEmitters.Length; i++ )
		{
			var e = emitters[i];
			serializedEmitters[i] = new SerializedEmitter( e.SoundName, e.Position.x, e.Position.y, e.Position.z, e.Radius, e.Volume );
		}

		var serializedZones = new SerializedZone[zones?.Count ?? 0];
		for ( var i = 0; i < serializedZones.Length; i++ )
		{
			var z = zones[i];
			serializedZones[i] = new SerializedZone( z.SoundName, z.Position.x, z.Position.y, z.Position.z, z.Radius );
		}

		EncodedEmitters = serializedEmitters.Length > 0 ? JsonSerializer.Serialize( serializedEmitters ) : null;
		EncodedZones = serializedZones.Length > 0 ? JsonSerializer.Serialize( serializedZones ) : null;
		Restore();
	}

	protected override void OnEnabled()
	{
		Restore();
		_sinceRefresh = RefreshInterval;
	}

	protected override void OnUpdate()
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer )
			return;

		if ( !_restored )
			Restore();

		if ( _emitters.Count == 0 && _zones.Count == 0 )
			return;

		if ( _sinceRefresh < RefreshInterval )
			return;
		_sinceRefresh = 0f;

		if ( R2.MilesPlayer.Bank is null )
			return;

		var listener = Sound.Listener.Position;
		UpdateEmitters( listener );
		UpdateSoundscapes( listener );
	}

	protected override void OnDisabled() => StopAll();

	protected override void OnDestroy() => StopAll();

	private void Restore()
	{
		if ( _restored )
			return;
		_restored = true;
		_emitters.Clear();
		_zones.Clear();

		if ( !string.IsNullOrEmpty( EncodedEmitters ) )
		{
			var decoded = JsonSerializer.Deserialize<SerializedEmitter[]>( EncodedEmitters ) ?? [];
			foreach ( var item in decoded )
			{
				if ( string.IsNullOrWhiteSpace( item.SoundName ) )
					continue;
				var radius = item.Radius > 0f && float.IsFinite( item.Radius ) ? item.Radius : 1024f;
				var volume = Math.Clamp( float.IsFinite( item.Volume ) ? item.Volume : 1f, 0.05f, 1f );
				var stopRadius = radius * HysteresisScale;
				_emitters.Add( new EmitterState
				{
					Definition = new Emitter( item.SoundName, new Vector3( item.X, item.Y, item.Z ), radius, volume ),
					PlayDistanceSquared = radius * radius,
					StopDistanceSquared = stopRadius * stopRadius,
				} );
			}
		}

		if ( !string.IsNullOrEmpty( EncodedZones ) )
		{
			var decoded = JsonSerializer.Deserialize<SerializedZone[]>( EncodedZones ) ?? [];
			foreach ( var item in decoded )
			{
				if ( string.IsNullOrWhiteSpace( item.SoundName ) )
					continue;
				var radius = item.Radius > 0f && float.IsFinite( item.Radius ) ? item.Radius : 2048f;
				_zones.Add( new ZoneState
				{
					Definition = new SoundscapeZone( item.SoundName, new Vector3( item.X, item.Y, item.Z ), radius ),
					RadiusSquared = radius * radius,
				} );
			}
		}
	}

	private void UpdateEmitters( Vector3 listener )
	{
		if ( _emitters.Count == 0 )
			return;

		_candidates.Clear();
		foreach ( var state in _emitters )
		{
			state.Keep = false;
			var distSq = state.Definition.Position.DistanceSquared( listener );
			// A completed one-shot must not restart every refresh or occupy a voice slot.
			if ( distSq > state.StopDistanceSquared )
				state.CompletedInRange = false;
			else if ( state.Voices is { Count: > 0, HasLoop: false, IsActive: false } )
				state.CompletedInRange = true;

			if ( RealTime.Now < state.NextRetryAt )
				continue;

			var threshold = state.IsPlaying ? state.StopDistanceSquared : state.PlayDistanceSquared;
			if ( !state.CompletedInRange && distSq <= threshold )
				_candidates.Add( (state, distSq) );
		}

		_candidates.Sort( static ( a, b ) => a.DistanceSquared.CompareTo( b.DistanceSquared ) );
		var keepCount = Math.Min( _candidates.Count, MaxActiveEmitters );
		for ( var i = 0; i < keepCount; i++ )
			_candidates[i].State.Keep = true;

		for ( var i = 0; i < _emitters.Count; i++ )
		{
			var state = _emitters[i];
			if ( !state.Keep && (state.IsPlaying || state.Anchor.IsValid() || state.Voices is not null) )
				StopEmitter( state );
		}

		// Retries and replays share the start budget, so rotate through emitters instead of letting the first ones spend it every refresh.
		var startCursor = _nextStartEmitter;
		var startsRemaining = MaxStartsPerRefresh;
		for ( var offset = 0; offset < _emitters.Count && startsRemaining > 0; offset++ )
		{
			var i = (startCursor + offset) % _emitters.Count;
			var state = _emitters[i];
			if ( !state.Keep || state.IsPlaying )
				continue;

			startsRemaining--;
			_nextStartEmitter = (i + 1) % _emitters.Count;
			StartEmitter( state, i );
		}
	}

	private void StartEmitter( EmitterState state, int index )
	{
		StopEmitterVoices( state );
		if ( !state.Anchor.IsValid() )
		{
			state.Anchor = new GameObject( GameObject, true, $"r2_ambient_{index}" )
			{
				Flags = GameObjectFlags.NotSaved | GameObjectFlags.Hidden,
				NetworkMode = NetworkMode.Never,
				WorldPosition = state.Definition.Position,
			};
		}

		state.Voices = R2.MilesPlayer.Play(
			state.Definition.SoundName,
			state.Anchor,
			world: true,
			volumeScale: state.Definition.Volume * EmitterVolumeScale,
			captions: false );

		if ( state.Voices is not { IsActive: true } )
		{
			StopEmitter( state );
			state.NextRetryAt = RealTime.Now + FailedEmitterRetryCooldown;
		}
	}

	private static void StopEmitter( EmitterState state )
	{
		StopEmitterVoices( state );
		if ( state.Anchor.IsValid() )
			state.Anchor.Destroy();
		state.Anchor = null;
	}

	private static void StopEmitterVoices( EmitterState state )
	{
		state.Voices?.Stop( EmitterStopFade );
		state.Voices = null;
	}

	private void UpdateSoundscapes( Vector3 listener )
	{
		if ( _zones.Count == 0 )
			return;

		ZoneState bestZone = null;
		var bestRadius = float.MaxValue;
		var bestDistSq = float.MaxValue;
		foreach ( var zone in _zones )
		{
			var distSq = zone.Definition.Position.DistanceSquared( listener );
			if ( distSq > zone.RadiusSquared )
				continue;
			if ( zone.Definition.Radius < bestRadius || (zone.Definition.Radius == bestRadius && distSq < bestDistSq) )
			{
				bestZone = zone;
				bestRadius = zone.Definition.Radius;
				bestDistSq = distSq;
			}
		}

		var nextSound = bestZone?.Definition.SoundName;
		var playing = _soundscapeVoices is { IsActive: true };
		var unchanged = string.Equals( nextSound, _activeSoundscape, StringComparison.OrdinalIgnoreCase );
		if ( unchanged )
		{
			if ( nextSound is null || playing || RealTime.Now < _soundscapeRetryAt )
				return;
		}

		_soundscapeVoices?.Stop( SoundscapeStopFade );
		_soundscapeVoices = null;

		if ( !unchanged )
		{
			_activeSoundscape = nextSound;
			_soundscapeRetryAt = 0f;
		}

		if ( string.IsNullOrEmpty( nextSound ) )
			return;

		_soundscapeVoices = R2.MilesPlayer.Play(
			nextSound,
			GameObject,
			world: false,
			volumeScale: SoundscapeVolumeScale,
			captions: false );

		if ( _soundscapeVoices is not { IsActive: true } )
			_soundscapeRetryAt = RealTime.Now + FailedSoundscapeRetryCooldown;
	}

	private void StopAll()
	{
		foreach ( var state in _emitters )
		{
			StopEmitter( state );
			state.NextRetryAt = 0f;
			state.CompletedInRange = false;
		}

		_soundscapeVoices?.Stop( SoundscapeStopFade );
		_soundscapeVoices = null;
		_activeSoundscape = null;
		_soundscapeRetryAt = 0f;
	}
}
