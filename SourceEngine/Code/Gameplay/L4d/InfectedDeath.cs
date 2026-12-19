using System;
using Sandbox.Npcs;

namespace Source1.L4d;

/// <summary>
/// How a common infected dies: its corpse plays one of the model's death clips by cause, then falls as a ragdoll.
/// A slashing melee kill uses ACT_SLASH_DEATH_*, a blunt one ACT_BLUDGEON_DEATH_*, a shotgun kill throws it the way the
/// pellets went (ACT_TERROR_DIE_*_FROM_SHOTGUN), a running one ACT_TERROR_DIE_WHILE_RUNNING, otherwise
/// ACT_TERROR_DIE_FROM_STAND. Headshots, blasts, crushing and fire drop it straight to the ragdoll.
/// The choice by cause follows how the model's death set is grouped; no game file states it.
/// </summary>
[Title( "L4D Infected Death" )]
[Category( "Left 4 Dead" )]
public sealed class InfectedDeath : Component, Component.IDamageable.IEvents
{
	/// <summary>Faster than this, in units per second, it dies running.</summary>
	const float RunningSpeed = 120;

	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent e )
	{
		// The ragdoll may be the creature's own model child rather than an object of its own
		if ( e.Victim != GameObject || !e.Ragdoll.IsValid() || e.Ragdoll.GetComponentInChildren<SkinnedModelRenderer>() is not { Model: { } model } renderer )
			return;
		var tags = e.DamageInfo?.Tags;
		if ( tags is not null && (tags.Contains( DamageTags.Explosion ) || tags.Contains( DamageTags.Crush ) || tags.Contains( DamageTags.Burn )
			|| tags.Contains( "fire" ) || tags.Contains( DamageTags.Headshot ) || e.DamageInfo.Hitbox?.Tags.Contains( DamageTags.Headshot ) == true) )
			return;

		var sequences = ModelSequences.Of( model );
		var speed = GetComponent<BaseNpc>()?.Animation?.MoveVelocity.WithZ( 0 ).Length ?? 0;
		// Where the hit came from, in the body's frame
		var from = WorldRotation.Inverse * ((e.DamageInfo?.Origin ?? WorldPosition) - WorldPosition).WithZ( 0 ).Normal;
		var side = MathF.Abs( from.y ) > MathF.Abs( from.x ) ? from.y > 0 ? "RIGHT" : "LEFT" : "BACK";
		var thrown = MathF.Abs( from.x ) >= MathF.Abs( from.y ) ? from.x > 0 ? "BACKWARD" : "FORWARD" : from.y > 0 ? "RIGHTWARD" : "LEFTWARD";
		var seed = Game.Random.Next();
		string Pick( string activity ) => sequences.PickActivity( activity, seed ) is { } clip && clip.StartsWith( "Headshot", StringComparison.OrdinalIgnoreCase )
			? sequences.WithActivity( activity ).Select( s => s.Name ).FirstOrDefault( n => !n.StartsWith( "Headshot", StringComparison.OrdinalIgnoreCase ) && model.AnimationClips().ContainsKey( n ) )
			: sequences.PickActivity( activity, seed );
		var melee = tags?.Contains( DamageTags.Melee ) == true;
		var clip = (melee ? Pick( tags.Contains( "slash" ) ? $"ACT_SLASH_DEATH_{side}" : $"ACT_BLUDGEON_DEATH_{side}" ) : null)
			?? (tags?.Contains( "buckshot" ) == true ? Pick( $"ACT_TERROR_DIE_{thrown}_FROM_SHOTGUN" ) : null)
			?? (speed > RunningSpeed ? Pick( "ACT_TERROR_DIE_WHILE_RUNNING" ) : null)
			?? Pick( "ACT_TERROR_DIE_FROM_STAND" );
		if ( clip is null )
			return;
		// Before the ragdoll's first step: a moving root body would carry the corpse's origin to the hip.
		var body = renderer.GameObject;
		if ( body.GetComponent<ModelPhysics>() is { } physics )
			physics.MotionEnabled = false;
		body.WorldTransform = WorldTransform;
		var pose = body.AddComponent<R2.DeathPose>();
		pose.Clip = clip;
		pose.Anchor = WorldTransform;
	}
}
