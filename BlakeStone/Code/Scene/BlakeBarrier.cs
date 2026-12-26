using Sandbox;
using System;
using System.Collections.Generic;
using static BlakeStone.Floor;

namespace BlakeStone;

public sealed class WallSwitch : BlakeUse
{
	[Property] public int Cell { get; set; }
	[Property] public int Code { get; set; }
	[Property] public ModelRenderer Lit { get; set; }
	[Property] public ModelRenderer Dark { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( Apply ) )] public bool Darkened { get; internal set; }
	protected override void OnStart() => Apply( false, Darkened );
	void Apply( bool old, bool dark )
	{
		if ( Lit.IsValid() ) Lit.Enabled = !dark;
		if ( Dark.IsValid() ) Dark.Enabled = dark;
	}
	protected override void Operate( PlayerController player ) => World.Flip( Code, player );
}

public sealed class BlakeBarrier : Component
{
	[Property] public BlakeWorld World { get; set; }
	[Property] public int Code { get; set; }
	[Property] public bool Arc { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( Apply ) )] public int Frame { get; private set; }
	BarrierPhase phase;
	internal BarrierPhase Save() => phase;
	internal void Restore( BarrierPhase saved )
	{
		phase = saved;
		Frame = phase.Frame;
	}
	BoxCollider box;
	SpriteRenderer image;
	static int RandomByte() => Game.Random.Int( 0, 255 );

	protected override void OnStart()
	{
		box = GetComponent<BoxCollider>( true );
		if ( Networking.IsHost && phase.Delay == 0 && phase.Frame != 3 )
		{
			phase.Start( RandomByte );
			Frame = phase.Frame;
		}
		if ( !Application.IsHeadless ) image = World.Billboard( GameObject, Tile, Height );
		Apply( 0, Frame );
	}

	void Apply( int old, int frame )
	{
		if ( box.IsValid() ) box.Enabled = frame != 3;
		if ( image.IsValid() ) image.Sprite = World.Image( (Arc ? 702 : 706) + frame );
	}

	protected override void OnUpdate()
	{
		if ( image.IsValid() && Scene.Camera.IsValid() )
			image.Enabled = (Scene.Camera.WorldPosition - WorldPosition - Vector3.Up * (Height / 2)).LengthSquared <= 4000 * 4000;
	}

	internal void Step( int tics, bool on )
	{
		// Contact uses the current phase, before processing a switch or advancing animation.
		foreach ( var actor in World.Actors )
		{
			if ( !actor.IsValid() || actor.Health <= 0 || actor.Position.z < -4 || actor.Position.z >= Height ||
				BlakeWorld.Distance( LocalPosition, actor.Position ) != 0 ) continue;
			// Lua only changes the latch on contact, including the first off phase.
			if ( !actor.Catalogue ) actor.BarrierDamage = phase.Frame != 3;
			if ( phase.Frame == 3 || RandomByte() >= 0x7f || !actor.Shootable ) continue;
			var hit = new DamageInfo( 500, GameObject, GameObject ) { Position = actor.WorldPosition };
			hit.Tags.Add( "shock" );
			actor.Hit( hit );
			if ( !IsValid || !World.IsValid() ) return;
		}
		if ( Arc && phase.Frame != 3 && RandomByte() < 0x10 )
		{
			const float distance = 0x16000 / 65536f * Tile;
			foreach ( var controller in Scene.GetAllComponents<PlayerController>() )
			{
				if ( controller.GetComponentInParent<IDamageable>() is not { Health: > 0 } target ) continue;
				var pos = controller.WorldPosition;
				var p = pos - World.WorldPosition;
				if ( p.x < 0 || p.y < 0 || p.x >= 64 * Tile || p.y >= 64 * Tile || p.z < -4 || p.z >= Height ) continue;
				var delta = pos - WorldPosition;
				if ( MathF.Abs( delta.x ) > distance || MathF.Abs( delta.y ) > distance ) continue;
				target.OnDamage( new DamageInfo( 4, GameObject, GameObject ) { Position = pos } );
				if ( !IsValid || !World.IsValid() ) return;
				World.PlayCue( 25, WorldPosition + Vector3.Up * (Height / 2) );
			}
		}
		phase.Advance( tics, on, RandomByte );
		if ( Frame != phase.Frame ) Frame = phase.Frame;
	}
}

public sealed partial class BlakeWorld
{
	[Property] public List<WallSwitch> Switches { get; set; } = [];
	[Property] public List<BlakeBarrier> Barriers { get; set; } = [];
	Circuits circuits => campaign.Circuits;
	int barrierStamp;

	internal void Flip( int code, PlayerController player )
	{
		if ( code >= 0 )
		{
			circuits.Flip( code );
			foreach ( var sw in Switches )
			{
				if ( !sw.IsValid() || sw.Code != code ) continue;
				sw.Darkened = !circuits.Enabled( code );
				Areas.Set( sw.Cell % 64, sw.Cell / 64, sw.Darkened ? 57 : 45 );
			}
		}
		PlayCue( 64 + (code < 0 ? 6 : 97), player.WorldPosition );
		Display( player, Circuits.Message( code, circuits.Enabled( code ) ) );
	}

	void StepBarriers()
	{
		if ( !Networking.IsHost || Areas == null || Barriers.Count == 0 ) return;
		int stamp = (int)MathF.Floor( Time.Now * 70 );
		int tics = Math.Min( 10, stamp - barrierStamp );
		barrierStamp = stamp;
		if ( tics <= 0 ) return;
		foreach ( var b in Barriers )
		{
			if ( b.IsValid() ) b.Step( tics, circuits.Enabled( b.Code ) );
			if ( !IsValid ) return;
		}
	}
}
