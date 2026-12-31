using System;
using SithEngine.Sith;

namespace SithEngine;

/// <summary>
/// Full Sith Engine .SND foley &amp; voice manager for SithNpc:
/// enforces 0x10000 (VOICE) single-voice lockout, damage-type hurt routing,
/// .SND volume/radius metadata, and multiplayer RPC broadcast.
/// </summary>
internal sealed class SithNpcAudio
{
	private const uint FlagVoice = 0x10000u;
	private const uint FlagHighPrio = 0x0300u;

	private readonly SithNpc _npc;
	private SndClassFile _soundClass;
	private SndClassFile _fallbackSoundClass;
	private float _voiceLockedUntil;
	private SoundHandle _fallingHandle;
	private SoundFile _hoverSound;
	private float _hoverVolume = 0.7f;
	private SoundHandle _hoverHandle;
	private bool _hoverLookupDone;

	public SithNpcAudio( SithNpc npc )
	{
		_npc = npc;
	}

	public void Initialize( SithMount mount, string soundClassName, string fallbackSoundClassName = null )
	{
		_soundClass = !string.IsNullOrWhiteSpace( soundClassName )
			? mount?.FindSoundClass( soundClassName )
			: null;
		_fallbackSoundClass = !string.IsNullOrWhiteSpace( fallbackSoundClassName )
			? mount?.FindSoundClass( fallbackSoundClassName )
			: null;
		_voiceLockedUntil = 0f;
		StopHoverLoop();
		_hoverSound = null;
		_hoverLookupDone = false;
	}

	public bool HasEvent( string eventName )
	{
		var entries = GetEntries( eventName );
		return entries is { Count: > 0 };
	}

	public bool PlayRandom( string eventName, Vector3 pos, bool overrideVoice = false, float volumeScale = 1f )
	{
		var entries = GetEntries( eventName );
		if ( entries is null || entries.Count == 0 )
			return false;

		var chosen = entries[Game.Random.Int( 0, entries.Count - 1 )];
		return PlayEntry( chosen, pos, overrideVoice, volumeScale );
	}

	public bool PlayFirst( string eventName, Vector3 pos, bool overrideVoice = false, float volumeScale = 1f )
	{
		var entries = GetEntries( eventName );
		if ( entries is null || entries.Count == 0 )
			return false;

		return PlayEntry( entries[0], pos, overrideVoice, volumeScale );
	}

	public bool PlayScaled( string eventName, float ratio, Vector3 pos, bool overrideVoice = false, float volumeScale = 1f )
	{
		var entries = GetEntries( eventName );
		if ( entries is null || entries.Count == 0 )
			return false;

		int idx = Math.Clamp( (int)MathF.Floor( Math.Clamp( ratio, 0f, 0.999f ) * entries.Count ), 0, entries.Count - 1 );
		return PlayEntry( entries[idx], pos, overrideVoice, volumeScale );
	}

	public void PlayHurt( in DamageInfo damage, float remainingHealth, Vector3 pos )
	{
		if ( damage.Damage < 3f )
			return;

		float ratio = Math.Clamp( damage.Damage / MathF.Max( 1f, remainingHealth ) * 1.5f, 0f, 1f );
		string primaryEvent;
		if ( damage.Tags.Contains( "fire" ) || damage.Tags.Contains( "blast" ) || damage.Tags.Contains( "explosion" ) )
			primaryEvent = "hurtfire";
		else if ( damage.Tags.Contains( "bullet" ) || damage.Tags.Contains( "energy" ) )
			primaryEvent = "hurtenergy";
		else if ( damage.Tags.Contains( "force" ) || damage.Tags.Contains( "magic" ) )
			primaryEvent = "hurtmagic";
		else if ( damage.Tags.Contains( "saber" ) || damage.Tags.Contains( "melee" ) )
			primaryEvent = "hurtspecial";
		else
			primaryEvent = "hurtimpact";

		if ( PlayScaled( primaryEvent, ratio, pos ) )
			return;

		if ( primaryEvent != "hurtenergy" && PlayScaled( "hurtenergy", ratio, pos ) )
			return;

		if ( primaryEvent != "hurtimpact" && PlayScaled( "hurtimpact", ratio, pos ) )
			return;

		if ( !string.IsNullOrWhiteSpace( _npc.HitSoundUrl ) )
			_npc.BroadcastPlaySound( _npc.HitSoundUrl, pos, 0.9f, -1f, -1f );
	}

	public void PlayDeath( bool violent, Vector3 pos )
	{
		StopFallingScream();
		StopHoverLoop();

		string ev = violent && HasEvent( "death2" ) ? "death2" : "death1";
		if ( PlayRandom( ev, pos, overrideVoice: true ) )
			return;

		if ( ev != "death1" && PlayRandom( "death1", pos, overrideVoice: true ) )
			return;

		if ( !_npc.ExplodesOnDeath && !string.IsNullOrWhiteSpace( _npc.DeathSoundUrl ) )
			_npc.BroadcastPlaySound( _npc.DeathSoundUrl, pos, 1f, -1f, -1f );
	}

	public void PlayCorpseHit( Vector3 pos )
	{
		PlayRandom( "corpsehit", pos, overrideVoice: true, volumeScale: 0.9f );
	}

	public void PlayFootstep( bool left, bool running, string surfaceTag, Vector3 pos )
	{
		string side = left ? "l" : "r";
		string gait = running ? "run" : "walk";
		string surf = string.IsNullOrWhiteSpace( surfaceTag ) ? "hard" : surfaceTag;

		if ( !PlayRandom( $"{side}{gait}{surf}", pos, overrideVoice: false, volumeScale: 0.55f ) && surf != "hard" )
			PlayRandom( $"{side}{gait}hard", pos, overrideVoice: false, volumeScale: 0.55f );
	}

	public void PlayLanding( float impactSpeed, string surfaceTag, Vector3 pos )
	{
		if ( impactSpeed > 480f && PlayRandom( "landhurt", pos, overrideVoice: true ) )
			return;

		string surf = string.IsNullOrWhiteSpace( surfaceTag ) ? "hard" : surfaceTag;
		if ( !PlayRandom( $"land{surf}", pos, overrideVoice: false, volumeScale: 0.75f ) && surf != "hard" )
			PlayRandom( "landhard", pos, overrideVoice: false, volumeScale: 0.75f );
	}

	public void MaintainFallingScream( bool screaming, Vector3 pos )
	{
		if ( Application.IsDedicatedServer )
			return;

		if ( !screaming )
		{
			StopFallingScream();
			return;
		}

		if ( _fallingHandle is { IsValid: true, IsStopped: false } )
		{
			_fallingHandle.Position = pos;
			return;
		}

		var entries = GetEntries( "falling" );
		if ( entries is null || entries.Count == 0 )
			return;

		var mount = _npc.ContentMount;
		var url = mount?.FindSoundUrl( entries[0].WavFile );
		if ( !string.IsNullOrWhiteSpace( url ) )
			_fallingHandle = SithMount.PlaySoundAtPosition( url, pos, entries[0].Volume );
	}

	public void StopFallingScream()
	{
		SithMount.StopSoundHandle( ref _fallingHandle, 0.05f );
	}

	/// <summary>Maintains looping .SND activate/hover ambience (e.g., ProbeDroidLoop01.wav / SProbeHover01.wav 0x801).</summary>
	public void MaintainHoverLoop( bool active, Vector3 pos )
	{
		if ( Application.IsDedicatedServer )
			return;

		if ( !active )
		{
			StopHoverLoop();
			return;
		}

		if ( !_hoverLookupDone )
		{
			_hoverLookupDone = true;
			var entries = GetEntries( "activate" );
			if ( entries is not null )
			{
				for ( int i = 0; i < entries.Count; i++ )
				{
					if ( (entries[i].Flags & 0x1u) != 0u )
					{
						_hoverSound = _npc.ContentMount?.LoadLoopingSound( entries[i].WavFile );
						_hoverVolume = Math.Clamp( entries[i].Volume * 0.65f, 0.15f, 0.85f );
						break;
					}
				}
			}
		}

		if ( _hoverSound is not null )
			SithMount.MaintainLoopAtPosition( ref _hoverHandle, _hoverSound, pos, _hoverVolume );
	}

	public void StopHoverLoop()
	{
		SithMount.StopSoundHandle( ref _hoverHandle, 0.08f );
	}

	public bool PlayWeaponFire( bool altFire, Vector3 pos, string fallbackWav = null )
	{
		string ev = altFire ? "fire2" : "fire1";
		if ( PlayFirst( ev, pos, overrideVoice: false, volumeScale: 0.95f ) )
			return true;

		if ( !string.IsNullOrWhiteSpace( fallbackWav ) &&
			_npc.ContentMount?.FindSoundUrl( fallbackWav ) is { } url )
		{
			_npc.BroadcastPlaySound( url, pos, 0.95f, -1f, -1f );
			return true;
		}

		return false;
	}

	private IReadOnlyList<SndClassEntry> GetEntries( string eventName )
	{
		if ( string.IsNullOrWhiteSpace( eventName ) )
			return null;

		var entries = _soundClass?.GetAll( eventName );
		if ( entries is { Count: > 0 } )
			return entries;

		return _fallbackSoundClass?.GetAll( eventName );
	}

	private bool PlayEntry( SndClassEntry entry, Vector3 pos, bool overrideVoice, float volumeScale )
	{
		if ( entry is null )
			return false;

		bool isVoice = (entry.Flags & FlagVoice) != 0u;
		bool highPrio = overrideVoice || (entry.Flags & FlagHighPrio) != 0u;
		if ( isVoice && !highPrio && Time.Now < _voiceLockedUntil )
			return false;

		var mount = _npc.ContentMount;
		var url = mount?.FindSoundUrl( entry.WavFile );
		if ( string.IsNullOrWhiteSpace( url ) )
			return false;

		if ( isVoice )
		{
			float dur = Math.Clamp( mount.GetSoundDurationSeconds( entry.WavFile, 1.4f ), 0.55f, 4.5f );
			_voiceLockedUntil = Time.Now + dur;
		}

		float scale = mount?.UnitScale ?? 400f;
		float minRad = entry.MinRadius > 0f ? entry.MinRadius * scale : -1f;
		float maxRad = entry.MaxRadius > 0f ? entry.MaxRadius * scale : -1f;
		float vol = Math.Clamp( entry.Volume * volumeScale, 0.05f, 1f );

		_npc.BroadcastPlaySound( url, pos, vol, minRad, maxRad );
		return true;
	}
}
