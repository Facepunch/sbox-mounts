using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.Npcs;
using Prey.Maps;

namespace Prey;

/// <summary>One of the game's grenades, once it's out of the hand. It gets ready, waits for someone to come near, and goes off.</summary>
[Title( "Prey Charge" ), Category( "Prey" ), Icon( "brightness_low" ), Hide]
public sealed class PreyCharge : Component
{
	/// <summary>How long it takes to get ready, how long it then waits, and how near someone sets it off sooner. As in the game.</summary>
	const float Arms = 2, Waits = 1.5f, Near = 5 * Space.Metre;

	[Sync( SyncFlags.FromHost )] public string KindId { get; set; }

	/// <summary>0 is on its way, 1 ready, 2 at it, and 3 done.</summary>
	[Sync( SyncFlags.FromHost ), Change( nameof( OnStage ) )] public int Stage { get; private set; }

	WeaponKind kind;
	WeaponKind Kind => kind ??= WeaponKind.Get( KindId );
	GameObject by;
	Rigidbody body;
	TimeSince since;
	TimeUntil again;
	EffectPlayer glow;

	/// <summary>Host only.</summary>
	internal static void Throw( Scene scene, WeaponKind kind, Vector3 from, Vector3 velocity, GameObject by )
	{
		if ( PreyGameMount.Current is not { } host )
			return;
		var go = scene.CreateObject( false );
		go.Name = kind.Title;
		go.WorldPosition = from;
		go.WorldRotation = Rotation.LookAt( velocity.WithZ( 0 ) );
		go.Tags.Add( "removable" );
		var model = Model.Load( host.ModelUri( kind ) );
		go.AddComponent<ModelRenderer>().Model = model;
		go.AddComponent<ModelCollider>().Model = model;
		var body = go.AddComponent<Rigidbody>();
		body.MassOverride = kind.Mass;
		body.EnableImpactDamage = false;
		body.AngularDamping = 1.5f;
		var charge = go.AddComponent<PreyCharge>();
		(charge.KindId, charge.by, charge.body) = (kind.Id, by, body);
		go.Enabled = true;
		body.Velocity = velocity;
		body.AngularVelocity = Vector3.Random * (velocity.Length > 300 ? 6 : 1);
		go.NetworkSpawn();
	}

	protected override void OnStart()
	{
		since = 0;
		if ( Stage != 0 )
			OnStage( 0, Stage );
	}

	string Glow => "PlayerWeapons.Grenade." + Kind.Charge switch
	{
		ChargeKind.Emp => "EMP.EMP_LightingFriendlyArmed", ChargeKind.Lure => "Lure.Lure_LightingFriendlyArmed",
		ChargeKind.Recycler => "Recycler.Recycler_LightingFriendlyArmed", _ => "NullWaveGenerator.NullWave_LightingFriendlyArmed",
	};

	void OnStage( int before, int after )
	{
		if ( Application.IsDedicatedServer || Kind is null )
			return;
		glow?.Stop();
		glow = null;
		if ( after == 1 )
		{
			glow = EffectPlayer.At( Scene, new Transform( WorldPosition ), GameObject, 0, 1, Glow );
			TyphonSpot.Leave( Scene, WorldPosition, new[] { "Play_Grenade_Detonation_Warning" } );
		}
		else if ( after == 2 )
		{
			var (effect, sound) = Kind.Charge == ChargeKind.Lure ? ("PlayerWeapons.Grenade.Lure.LureFlare_02", "Play_Typhon_Lure_Start") : ("PlayerWeapons.Grenade.Recycler.RecyclerGrenade_00", "Play_RecyclerGrenade_Whirlwind_LP");
			glow = EffectPlayer.At( Scene, new Transform( WorldPosition ), GameObject, 0, 1, effect );
			TyphonSpot.Put( GameObject, sound );
			if ( Kind.Charge == ChargeKind.Lure )
				TyphonEffects.Light( GameObject, new Color( 1, 0.55f, 0.15f ), 5, 420 );
		}
	}

	protected override void OnDestroy() => glow?.Stop();

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || Kind is null )
			return;
		if ( Stage == 0 && body.IsValid() )
			PreyDart.Soften( body, by );
		switch ( Stage )
		{
			case 0 when since > Arms:
				Stage = 1;
				since = 0;
				break;
			case 1 when since > Waits || since > 0.2f && SomeoneNear():
				since = 0;
				switch ( Kind.Charge )
				{
					case ChargeKind.Emp: Stage = 3; Emp(); break;
					case ChargeKind.Nullwave: Stage = 3; Nullwave(); break;
					default: Stage = 2; break;
				}
				break;
			case 2 when Kind.Charge == ChargeKind.Lure:
				Lure();
				break;
			case 2:
				Whirl();
				break;
		}
	}

	bool SomeoneNear() => Around( Kind.Charge == ChargeKind.Recycler ? 4 * Space.Metre : Near ).Any( x => x is Typhon or Robot { IsCorrupted: true } );

	IEnumerable<BaseNpc> Around( float radius ) => Scene.GetAllComponents<BaseNpc>().Where( x => x.Health > 0 && MiddleOf( x ).Distance( WorldPosition ) < radius ).ToArray();
	static Vector3 MiddleOf( BaseNpc npc ) => npc is Typhon typhon ? typhon.Middle : Typhon.MiddleOf( npc.GameObject );

	void GoOff( float radius, BurstLook look, string sound, string effect )
	{
		TyphonBurst.Make( Scene, WorldPosition + Vector3.Up * 4, radius * Space.Metre * 0.5f, look, sound, effect );
		DestroyGameObject();
	}

	void Emp()
	{
		foreach ( var npc in Around( 8 * Space.Metre ) )
		{
			if ( npc is Robot robot )
				robot.Stun( 10 );
			// Those that are electric themselves can't take it
			else if ( npc is Typhon { KindId: "technopath" } or Typhon { KindId: "phantomvoltaic" } )
				((IDamageable)npc).OnDamage( new DamageInfo( 25, by, GameObject ) { Position = MiddleOf( npc ), Tags = new TagSet { "emp" } } );
		}
		GoOff( 8, BurstLook.Electric, "Play_Grenade_EMP_Blast", "PlayerWeapons.Grenade.EMP.EmpBase_00" );
	}

	void Nullwave()
	{
		foreach ( var npc in Around( 9 * Space.Metre ) )
		{
			if ( npc is Typhon typhon )
				typhon.Null( 20 );
			else if ( npc is Person person )
			{
				person.Suffer( Person.Nulled, 2 );
				person.Wake();
			}
			else if ( npc.GetComponent<TyphonThrall>() is { } thrall )
				thrall.Free();
		}
		GoOff( 9, BurstLook.Psychic, "Play_Nullwave_Transmitter_AOE_Start", "PlayerWeapons.Grenade.NullWaveGenerator.NullWave_Explosion_00" );
	}

	void Lure()
	{
		if ( again )
		{
			again = 0.5f;
			foreach ( var npc in Around( 20 * Space.Metre ) )
				(npc as Typhon)?.Attract( GameObject, 1.5f );
		}
		if ( since > 10 )
			GoOff( 2, BurstLook.Fire, "Play_Typhon_Lure_End", "PlayerWeapons.Grenade.Generic.SelfDestruct_00" );
	}

	// ---- Recycling

	const float Pulls = 4.5f * Space.Metre, Whirls = 2;

	static bool IsPart( GameObject go ) => go.GetComponentInParent<BaseNpc>( true ) is not null || go.GetComponentInParent<PlayerController>( true ) is not null || go.GetComponentInParent<BaseCombatWeapon>( true ) is { IsHeld: true };

	IEnumerable<Rigidbody> Things()
	{
		var seen = new HashSet<Rigidbody>();
		foreach ( var found in Scene.FindInPhysics( new Sphere( WorldPosition, Pulls ) ).ToArray() )
		{
			if ( found.GetComponentInParent<Rigidbody>() is { MotionEnabled: true } its && its != body && !IsPart( its.GameObject ) && its.GetComponent<StationShard>() is null && seen.Add( its ) )
				yield return its;
		}
	}

	void Whirl()
	{
		// It rises to where everything can get at it
		if ( body.IsValid() )
		{
			var ground = Scene.Trace.Ray( WorldPosition, WorldPosition + Vector3.Down * 60 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc" ).Run();
			body.Gravity = false;
			body.Velocity = Vector3.Lerp( body.Velocity, ground.Hit && ground.Distance < 40 ? Vector3.Up * 50 : Vector3.Zero, 0.2f );
			body.AngularVelocity = Vector3.Up * 12;
		}
		if ( since < Whirls )
		{
			foreach ( var thing in Things() )
			{
				var to = WorldPosition - thing.WorldPosition;
				float near = 1 - Math.Clamp( to.Length / Pulls, 0, 1 );
				thing.Velocity = Vector3.Lerp( thing.Velocity, to.Normal * (120 + near * 260) + to.Normal.Cross( Vector3.Up ) * 130 * (1 - near), 0.15f );
			}
			if ( !again )
				return;
			again = 0.25f;
			foreach ( var npc in Around( Pulls ) )
			{
				var pull = (WorldPosition - MiddleOf( npc )).Normal * 90 + Vector3.Up * 30;
				if ( npc is Typhon typhon )
					typhon.Shove( pull );
				else if ( npc is Robot robot )
					robot.Shove( pull );
			}
			return;
		}

		// And everything that's there comes to what it's made of
		int alive = 0, dead = 0;
		foreach ( var npc in Around( Pulls ) )
		{
			float far = MiddleOf( npc ).Distance( WorldPosition ) / Pulls;
			bool typhon = npc is Typhon;
			((IDamageable)npc).OnDamage( new DamageInfo( 200 * (1 - far * 0.5f), by, GameObject ) { Position = MiddleOf( npc ), Tags = new TagSet { "blast", "recycled" } } );
			if ( !npc.IsValid() || npc.Health <= 0 )
				alive += typhon ? 10 : 1;
		}
		foreach ( var player in Scene.GetAllComponents<PlayerController>().Where( x => x.WorldPosition.Distance( WorldPosition ) < Pulls ).ToArray() )
			player.GetComponent<IDamageable>()?.OnDamage( new DamageInfo( 80 * (1 - player.WorldPosition.Distance( WorldPosition ) / Pulls * 0.6f), by, GameObject ) { Position = WorldPosition, Tags = new TagSet { "blast" } } );
		foreach ( var thing in Things().Take( 40 ).ToArray() )
		{
			// The station's own things are everybody's for themselves, so those only get thrown about
			if ( thing.GameObject.Root is not { } root || !root.Tags.Has( "removable" ) || !root.Network.Active || root.GetComponentsInChildren<PlayerController>( true ).Any() )
				continue;
			dead++;
			root.Destroy();
		}
		var from = WorldPosition;
		GoOff( 4.5f, BurstLook.Kinetic, "Play_RecyclerGrenade_Explosion", "PlayerWeapons.Grenade.Recycler.Recycler_Flash_00" );
		Leave( Scene, from, "exotic", Math.Min( alive / 10, 3 ) );
		Leave( Scene, from, "organic", Math.Min( alive % 10, 3 ) );
		Leave( Scene, from, "mineral", Math.Min( (dead + 1) / 2, 4 ) );
		Leave( Scene, from, "synthetic", Math.Min( dead / 2, 4 ) );
	}

	static void Leave( Scene scene, Vector3 at, string what, int count )
	{
		var crafting = what switch { "exotic" => "exo", "organic" => "org", "mineral" => "min", _ => "syn" };
		if ( PropKind.Of( $"objects/pickups/crafting/crafting_ing_{crafting}.cgf" ) is not { } kind )
			return;
		for ( int i = 0; i < count; i++ )
		{
			var go = scene.CreateObject( false );
			go.Name = $"{what} material";
			go.WorldPosition = at + Vector3.Random * 14 + Vector3.Up * 6;
			go.WorldRotation = Rotation.Random;
			go.Tags.Add( "removable" );
			go.AddComponent<Prop>().Model = Model.Load( kind.Uri );
			go.Enabled = true;
			if ( go.GetComponent<Rigidbody>() is { } body )
				body.Velocity = Vector3.Random * 90 + Vector3.Up * 90;
			go.NetworkSpawn();
		}
	}
}
