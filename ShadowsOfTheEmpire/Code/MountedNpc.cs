using Sandbox;
using Sandbox.Npcs;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

// Register with NpcSensingSnapshot. The concrete receiver still implements
// IDamageable and owns its PC movement, animations and death sequence.
public abstract class MountedNpc : BaseNpc, Component.ICollisionListener
{
	// The runtime thumbnail renderer pushes a temporary non-editor scene
	// as ActiveScene and starts components. Leave the baked preview intact.
	internal static bool IsGameplay( Scene scene ) => Game.IsPlaying && !scene.IsEditor &&
		scene == Game.ActiveScene && scene.Name != "RenderGameObjectToBitmap";

	List<BaseCombatNpc> assigned;
	float nextCheck;
	bool registered;

	protected void RegisterActor( float height )
	{
		if ( !Networking.IsHost || Scene.IsEditor || registered ) return;
		EyeHeight = height;
		DisplayName = NpcFeed.For( this );
		Faction = Tags.Has( "swoop_gang" ) ? "swoop_gang" : Tags.Has( "ig88" ) ? "ig88" :
			Tags.Has( "sote_rebel" ) ? "sote_rebel" :
			this is EchoCombat { Beast: true } ? "wampa" :
			Tags.Has( "sewer_creature" ) ? "sewer_creature" : Tags.Has( "xizor" ) ? "xizor" : "imperial";
		if ( Faction == "imperial" ) Tags.Add( "imperial" );
		base.OnStart();
		registered = true;
		UpdateOpponents();
	}

	protected override void Think() { }

	// BaseNpc treats any health below one as lethal. PC receivers accept
	// fractional damage down to zero. Keep only the positive sub-unit part
	// separately so sensing and TakeDamage remain active until the last hit.
	[Sync( SyncFlags.FromHost )] float LastFraction { get; set; }
	protected float HitPoints
	{
		get => Health == 1 && LastFraction > 0 ? LastFraction : Health;
		set
		{
			LastFraction = value is > 0 and < 1 ? value : 0;
			Health = SensingHealth( value );
		}
	}

	static float SensingHealth( float hp ) => hp is > 0 and < 1 ? 1 : hp;

	// BaseNpc.Health invokes Kill synchronously below one HP. Its default
	// FinishDeath destroys the object before the PC receiver can release its
	// hull, signal a death relay or play the final clip. The owner decides when
	// to remove it. Walker zones live with the walker and tripod frames remain.
	protected override bool BeginDeathSequence( IDamageable.DeathEvent death )
	{
		ClearOpponents();
		if ( registered ) NpcFeed.Report( this, death );
		BeginPcDeath();
		return true;
	}

	protected virtual void BeginPcDeath() { }

	// Registration must not add stock physics-impact damage on top of the
	// mount's collision handlers. Direct BaseNpc hits use the same PC receiver
	// as traced IDamageable hits, including the walker's zone multipliers.
	void ICollisionListener.OnCollisionStart( Collision collision ) { }
	protected override void OnDamaging( IDamageable.DamageEvent hit )
	{
		if ( hit.Cancelled ) return;
		hit.Cancelled = true;
		((IDamageable)this).OnDamage( hit.DamageInfo );
	}

	protected override void OnUpdate()
	{
		if ( !registered || !Networking.IsHost ) return;
		if ( this is EchoZone or HothZone )
		{
			float hp = SensingHealth( ((IDamageable)this).Health );
			if ( Health != hp ) Health = hp;
		}
		if ( !Live ) { ClearOpponents(); return; }
		if ( Time.Now >= nextCheck ) UpdateOpponents();
	}

	// This controls reciprocal AI targeting only. Damage and script receivers
	// retain their own rules even while waiting for a campaign trigger.
	internal virtual bool CombatReady => true;
	bool Live => CombatReady && Active && ((IDamageable)this).Health > 0;

	bool Opponent( BaseCombatNpc npc ) => npc.Active && npc.Health > 0 &&
		npc.Faction != Factions.Citizen && ImperialTargets.Hostile( npc, this );

	void UpdateOpponents()
	{
		nextCheck = Time.Now + .5f;
		if ( !Live ) return;
		if ( assigned != null )
			for ( int i = assigned.Count - 1; i >= 0; --i )
			{
				var npc = assigned[i];
				if ( npc.IsValid() && Opponent( npc ) && npc.GetDisposition( GameObject ) == Disposition.Hostile ) continue;
				if ( npc.IsValid() && npc.GetDisposition( GameObject ) == Disposition.Hostile ) npc.ClearRelationship( GameObject );
				assigned.RemoveAt( i );
			}
		foreach ( var npc in Scene.GetAllComponents<BaseCombatNpc>() )
		{
			if ( !Opponent( npc ) || npc.GetDisposition( GameObject ) != Disposition.Neutral ) continue;
			npc.SetRelationship( GameObject, Disposition.Hostile );
			(assigned ??= new()).Add( npc );
		}
	}

	void ClearOpponents()
	{
		if ( assigned == null ) return;
		foreach ( var npc in assigned )
			if ( npc.IsValid() && npc.GetDisposition( GameObject ) == Disposition.Hostile )
				npc.ClearRelationship( GameObject );
		assigned = null;
	}

	protected override void OnDisabled()
	{
		ClearOpponents();
		base.OnDisabled();
	}

	protected override void OnDestroy()
	{
		ClearOpponents();
		base.OnDestroy();
	}
}
