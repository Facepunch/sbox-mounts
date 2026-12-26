using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

public sealed partial class GameMount
{
	// Windows sample table 4C568C. One lazy event per used ID per mount.
	readonly SoundEvent[] npcSounds = new SoundEvent[85];
	internal SoundEvent NpcSound( int id )
	{
		if ( !IsInstalled || id < 0 || id >= npcSounds.Length ) return null;
		if ( npcSounds[id] != null ) return npcSounds[id];
		string name = id switch
		{
			1 => "bikehit2", 11 => "conveyer", 15 => "crunch1", 16 => "crunch2", 17 => "crunch3", 20 => "dr-wlk-1",
			25 => "droiddn4", 27 => "droidup3", 29 => "ex-lrg1", 32 => "ex-tiny1",
			33 => "falcfly", 37 => "falclp2", 38 => "garddeth", 39 => "gardroar", 41 => "ig88tlk1",
			55 => "repeater", 72 => "trprdie1", 73 => "trprdie2", 74 => "trprdie4", 75 => "trprfall4", 83 => "wlkbst03",
			76 => "v-blast", 77 => "v-hey", 78 => "v-hey2", 79 => "v-stop", 80 => "v-there", 81 => "v-you",
			61 => "spdrgun2", 62 => "speeder", 67 => "target_4",
			_ => null
		};
		return name == null ? null : npcSounds[id] = Snowspeeder.SoundFor( name );
	}
}

internal static partial class NpcFx
{
	// 46F8F7..46F971 converts the input rate to a sample-rate multiplier
	// and applies a piecewise gain curve before the mixer.
	internal static float Gain( int volume )
	{
		float t = volume / 32700f;
		return volume > 16350 ? .3f + .7f * t : volume > 3270 ? .3375f + .625f * t : 4 * t;
	}

	internal static SoundEvent Sample( int id ) =>
		id >= 0 && Sandbox.Mounting.Directory.Get( "sote" ) is GameMount mount ? mount.NpcSound( id ) : null;

	// 43CF13 and 451BFB distinguish the first Spdr from other attackers.
	internal static void VehicleHit( Component actor, in DamageInfo hit, bool collapse = false )
	{
		bool speeder = hit.Attacker.IsValid() && hit.Attacker.GetComponentInParent<Snowspeeder>().IsValid();
		float pitch = collapse ? Game.Random.Float( .25f, .75f ) :
			speeder ? Game.Random.Float( .375f, .625f ) : Game.Random.Float( .125f, .375f );
		SoundAt( actor, 32, hit.Position, pitch, collapse || speeder ? 24000 : 32000 );
	}

	internal static void SoundAt( Component actor, int id, Vector3 point, float pitch, int volume )
	{
		if ( !Networking.IsHost ) return;
		Play( id, point, pitch, volume );
		if ( actor.IsValid() && actor.GameObject.Network.Active )
			EchoEncounter.RemoteSound( actor.Id, id, point, pitch, volume );
	}

	internal static void Play( int id, Vector3 point, float pitch, int volume )
	{
		if ( Sample( id ) is not {} sound ) return;
		var handle = Sound.Play( sound, point );
		handle.Pitch = pitch;
		handle.Volume = Gain( volume );
	}

	// A repeated PC request keeps the same handle until the sample changes,
	// the bank retires or the actor leaves the state.
	internal struct Channel
	{
		SoundEvent sample;
		SoundHandle handle;
		internal void Stop()
		{
			handle?.Stop();
			this = default;
		}
		internal void Update( int id, Vector3 point, float pitch, int volume )
		{
			var next = Sample( id );
			if ( sample != next ) Stop();
			if ( next == null ) return;
			if ( handle == null || handle.IsStopped )
			{
				sample = next;
				handle = Sound.Play( next, point );
			}
			handle.Position = point;
			handle.Pitch = pitch;
			handle.Volume = Gain( volume );
		}
	}
}

public sealed partial class EchoEncounter
{
	// Only the host submits a one-shot. Resolve the actor or OrdMotion run
	// on arrival so a retired encounter cannot send into the next map.
	internal static Component RemoteSource( Guid id )
	{
		if ( Networking.IsHost || Game.ActiveScene?.Directory.FindComponentByGuid( id ) is not Component owner ||
			!owner.IsValid() || !owner.Active || !owner.GameObject.Network.Active ) return null;
		return owner;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void RemoteSound( Guid id, int sample, Vector3 point, float pitch, int volume )
	{
		if ( RemoteSource( id ).IsValid() ) NpcFx.Play( sample, point, pitch, volume );
	}
}
