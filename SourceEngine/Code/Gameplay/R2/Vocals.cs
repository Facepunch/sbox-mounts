using System;
using Sandbox.Npcs;

namespace Source1.R2;

/// <summary>
/// Gives a Titanfall 2 NPC its voice for <see cref="NpcVoice"/>: IMC grunts one of the campaign's six battle chatter voices
/// at random (diag_imc_grunt1 to 6), as squads mix them, others a fixed one; Militia grunts have no chatter in the game.
/// Grunts also cry out when hurt (npc_grunt_pain), which their dialogue has no line for.
/// </summary>
[Title( "Titanfall 2 Vocals" )]
[Category( "Titanfall 2" )]
public sealed class Vocals : Component, Component.IDamageable.IEvents
{
	/// <summary>The voice prefix; {0} is replaced by a voice number from 1 to <see cref="Voices"/>.</summary>
	[Property] public string Voice { get; set; }
	[Property] public int Voices { get; set; } = 1;
	[Property] public string PainSound { get; set; }

	TimeSince _lastPain = 10;

	protected override void OnStart()
	{
		if ( !Networking.IsHost || string.IsNullOrEmpty( Voice ) )
			return;
		var voice = string.Format( Voice, Game.Random.Int( 1, Math.Max( Voices, 1 ) ) );
		switch ( GetComponent<BaseNpc>() )
		{
			case CombatNpc combat: combat.Voice = voice; break;
			case CreatureNpc creature: creature.Voice = voice; break;
		}
	}

	void Component.IDamageable.IEvents.OnDamaged( Component.IDamageable.DamageEvent e )
	{
		// NpcVoice's pain cooldown.
		if ( e.Victim != GameObject || string.IsNullOrEmpty( PainSound ) || _lastPain < 1.5f || GetComponent<BaseNpc>() is not { Health: > 0 } )
			return;
		_lastPain = 0;
		PlayPain();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayPain()
	{
		if ( Sounds.Sound( PainSound, MountContent.Of( GameObject ) ) is { } sound )
			Sound.Play( sound, WorldPosition + Vector3.Up * 60 );
	}
}
