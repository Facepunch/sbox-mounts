using System;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs;

namespace Source1;

/// <summary>
/// Speaks an NPC's line, a sound script's wave or a sentence's waves back to back, from the speaker's eyes. The line holds the
/// NPC's speech, so a higher priority line, the NPC's death or its removal cuts it off; a death line outlives its speaker.
/// </summary>
[Title( "Source Sentence Player" )]
[Category( "Source 1" )]
[Alias( "Source1.SourceSentencePlayer", "SourceSentencePlayer" )]
public sealed class SentencePlayer : Component
{
	/// <summary>A line without a sound level (a talker response) carries as SNDLVL_TALKING (80 dB): full volume up close, halving with each doubling of distance.</summary>
	const float TalkingMinDistance = 250;
	const float TalkingDistance = 6240;

	string[] _waves = [];
	float[] _pitch = [];
	float[] _volume = [];
	SoundEvent _level;
	int _next;
	bool _oneShot;
	SoundHandle _handle;
	internal SoundHandle VoiceHandle => _handle;
	internal WaveSentence Sentence { get; private set; }
	TimeUntil? _startSound;
	internal FaceScene ResponseScene { get; private set; }
	internal TimeSince ResponseAge { get; private set; }

	// Each listener plays the choreography belonging to the voice line they received.
	internal static void PlayResponse( BaseNpc npc, SoundEvent sound, string scene )
	{
		if ( sound.Sounds.Count == 0 ) return;
		var player = npc.GetOrAddComponent<SentencePlayer>();
		player.Flags |= ComponentFlags.NotNetworked;
		var wave = Game.Random.FromList( sound.Sounds ).ResourcePath;
		player.Begin( [wave], [sound.Pitch.GetValue()], [sound.Volume.GetValue()], sound.ResourcePath );
		var mount = Sandbox.Mounting.Directory.Get( MountContent.Of( wave ) ) as SourceGameMount;
		player.ResponseScene = mount?.FacialScene( scene );
		player.ResponseAge = 0;
		player._startSound = MathF.Max( 0, player.ResponseScene?.SpeechStart ?? 0 );
	}

	/// <summary>Host only: the speech this line holds; when the NPC's speech changes, the line was cut off.</summary>
	string _speech;
	TimeUntil _speechEnd;

	/// <summary>
	/// Speaks the waves (mount paths) as the NPC's speech, on the host; <paramref name="level"/> is the path of the sound script
	/// whose sound level they carry at. False when the speech layer refuses the line.
	/// </summary>
	public static bool TrySay( BaseNpc npc, string name, string[] waves, float[] pitch, float[] volume, string level, GameObject lookAt, string tag, int priority, string scene = null )
	{
		var source = Sandbox.Mounting.Directory.Get( MountContent.Of( npc.Renderer?.Model ) ) as SourceGameMount;
		var facial = source?.FacialScene( scene );
		var duration = 0.2f + (facial?.SpeechStart ?? 0);
		for ( var i = 0; i < waves.Length; i++ )
		{
			var length = source?.SpeechDuration( waves[i] ) ?? 0;
			if ( length <= 0 && !Application.IsHeadless && SoundFile.Load( waves[i] ) is { IsLoaded: true } file )
				length = file.Duration;
			duration += (length > 0 ? length / Math.Max( pitch[i], 0.1f ) : 0.6f) + 0.05f;
		}

		duration = MathF.Max( duration, facial?.Duration ?? 0 );
		if ( !npc.Speech.TrySay( name, new SpeechOptions { Duration = duration, LookAt = lookAt, Tags = [tag], Priority = priority } ) )
			return false;

		npc.GetComponent<ActorFace>()?.SetDialogue( facial is null ? null : scene );
		Play( npc.GameObject, waves, pitch, volume, level, facial?.SpeechStart ?? 0 );
		var player = npc.GetOrAddComponent<SentencePlayer>();
		player.Flags |= ComponentFlags.NotNetworked;
		player._speech = name;
		player._speechEnd = duration;
		return true;
	}

	/// <summary>Cuts the dying NPC's line and speaks its death line from where it fell, finishing after the NPC is gone.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	public static void SayDeath( GameObject speaker, Vector3 position, string[] waves, float[] pitch, float[] volume, string level )
	{
		if ( Application.IsHeadless ) return;
		if ( speaker.IsValid() && speaker.GetComponent<SentencePlayer>() is { } current )
			current.Stop();

		var go = new GameObject( true, "Source Sentence" );
		go.WorldPosition = position;
		var player = go.AddComponent<SentencePlayer>();
		player._oneShot = true;
		player.Begin( waves, pitch, volume, level );
	}

	/// <summary>Where the NPC speaks from, above its origin.</summary>
	public static Vector3 Mouth( BaseNpc npc ) => Vector3.Up * (npc.IsValid() ? npc.EyeHeight : 0);

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void Play( GameObject speaker, string[] waves, float[] pitch, float[] volume, string level, TimeUntil? start = null )
	{
		if ( Application.IsHeadless || !speaker.IsValid() ) return;

		var player = speaker.GetOrAddComponent<SentencePlayer>();
		player.Flags |= ComponentFlags.NotNetworked;
		player.Begin( waves, pitch, volume, level );
		player._startSound = start ?? 0;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Cut( GameObject speaker )
	{
		if ( speaker.IsValid() && speaker.GetComponent<SentencePlayer>() is { } player )
			player.Stop();
	}

	void Begin( string[] waves, float[] pitch, float[] volume, string level )
	{
		Stop();
		_waves = waves;
		_pitch = pitch;
		_volume = volume;
		_level = string.IsNullOrEmpty( level ) ? null : GameResource.Load<SoundEvent>( level );
		_next = 0;
		_startSound = 0;
	}

	void Stop()
	{
		_handle?.Stop();
		ResponseScene = null;
		Sentence = null;
		_waves = [];
		_speech = null;
	}

	protected override void OnUpdate()
	{
		if ( _speech is not null && Networking.IsHost )
		{
			var speaker = GetComponent<BaseNpc>();
			if ( speaker?.Speech?.CurrentSpeech != _speech )
			{
				GetComponent<ActorFace>()?.SetDialogue( null );
				if ( _speechEnd > 0 || speaker?.Health < 1 ) Cut( GameObject );
				_speech = null;
			}
		}

		if ( _startSound is { } start && start > 0 ) return;
		if ( _handle.IsValid() ) return;
		Sentence = null;

		if ( Application.IsDedicatedServer ) return;
		if ( _next >= _waves.Length )
		{
			_waves = [];
			if ( _oneShot )
				GameObject.Destroy();
			return;
		}

		var file = SoundFile.Load( _waves[_next] );
		var pitch = _pitch[_next];
		var volume = _volume[_next];
		_next++;
		if ( !file.IsValid() )
			return;

		// Visibility can suspend this component between receiving the line and playing its wave.
		var offset = _startSound is { } scheduled ? MathF.Max( 0, -(float)scheduled ) * pitch : 0;
		var duration = file.IsLoaded ? file.Duration : 0;
		if ( duration <= 0 && offset > Time.Delta * pitch && Sandbox.Mounting.Directory.Get( MountContent.Of( GameObject ) ) is SourceGameMount mount )
			duration = mount.SpeechDuration( _waves[_next - 1] );
		if ( duration > 0 && offset >= duration )
		{
			_startSound = (duration - offset) / pitch;
			return;
		}
		var npc = GetComponent<BaseNpc>();
		_handle = npc?.Renderer is { } renderer && renderer.IsValid() ? renderer.SpeakSound( file, volume, pitch, GameObject ) : Sound.PlayFile( file, volume, pitch );
		if ( !_handle.IsValid() )
			return;

		if ( offset > Time.Delta * pitch ) _handle.Time = offset;
		_startSound = null;
		WaveSentence.BySound.TryGetValue( file, out var sentence );
		Sentence = sentence;
		_handle.Parent = GameObject;
		_handle.FollowParent = true;
		_handle.LocalTransform = new Transform( Mouth( npc ) );
		_handle.Position = WorldTransform.PointToWorld( _handle.LocalTransform.Position );
		Attenuate( _handle, _level );
	}

	/// <summary>The line carries as its sound script's sound level does, or as talking when it has none.</summary>
	static void Attenuate( SoundHandle handle, SoundEvent level )
	{
		if ( level is null || level.UI || !level.DistanceAttenuation )
		{
			handle.FalloffMode = SoundFalloffMode.Physical;
			handle.MinDistance = TalkingMinDistance;
			handle.Distance = TalkingDistance;
			return;
		}

		handle.Distance = level.Distance;
		handle.MinDistance = level.MinDistance;
		handle.Falloff = level.Falloff;
		handle.FalloffMode = level.FalloffMode;
		handle.AirAbsorption = level.AirAbsorption;
		handle.OcclusionEnabled = level.OcclusionEnabled;
		handle.ReverbEnabled = level.ReverbEnabled;
	}

	protected override void OnDisabled() => Stop();

	protected override void OnDestroy() => Stop();
}
