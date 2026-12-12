using Sandbox.Npcs;
using System.Text.Json.Nodes;

namespace GoldSrc.Maps;

/// <summary>NPC state used by BSP entity scripting and checkpoints.</summary>
[Hide]
public abstract class MapNpc : BaseNpc
{
	[Property] public string ClassName { get; set; }
	[Property] public bool FadeCorpse { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public string ScriptedIdle { get; set; }
	[Property, Hide] public bool HoldIdleFrame { get; set; }

	internal abstract bool PerformingScript { get; }
	internal abstract void HoldMapPosition();
	internal abstract void StartScript( ScriptedSequence script, GameObject activator );
	internal abstract JsonNode CaptureCheckpoint();
	internal abstract void RestoreCheckpoint( JsonNode snapshot, MapState map, PlayerController player );
	internal abstract bool CanSpeakMapSentence( bool followersOnly, bool interrupt );
	internal abstract void SpeakMapSentence( string sentence, float duration, GameObject listener, float volume, float attenuation, bool silenceFriends );

	SoundHandle _voice;
	protected float VoiceAmplitude => _voice.IsValid() ? _voice.Amplitude.Clamp( 0, 1 ) : 0;
	internal int VoiceSerial { get; private set; }

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void StopVoice() => BeginVoice();

	internal int BeginVoice()
	{
		if ( _voice.IsValid() ) _voice.Stop();
		_voice = null;
		return ++VoiceSerial;
	}

	internal void TrackVoice( SoundHandle handle )
	{
		_voice = handle;
		if ( Health > 0 ) GoldSrcSoundEvents.Follow( handle, GameObject );
	}
}
