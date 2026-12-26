using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

public sealed partial class GallBoss : MountedNpc, Component.IDamageable
{
	const float Unit = PcMeshes.Scale;
	const float Step = .02f;
	[Property] public bool Standalone { get; set; }
	// The initial network update can arrive after OnStart. The default value
	// must not select Fett's model for a ship whose role has not arrived yet.
	public enum ActorRole : byte { Pending, Fett, SlaveI }
	[Property, Sync( SyncFlags.FromHost )] public ActorRole Role { get; set; }
	public bool Ship => Role == ActorRole.SlaveI;
	public EchoEncounter Encounter { get; set; }
	// Keep the authored scene link for loading. Local map roots have no network identity.
	[Property] public EchoEncounter SourceEncounter { get => GameObject.Network.Active ? null : Encounter; set => Encounter = value; }
	[Sync( SyncFlags.FromHost )] public int State { get; private set; } = 1;
	LevelData.GallActor source;
	GallBank bank;
	GallHatch hatch;
	Component target;
	GameObject[] joints;
	HullCollider[] hulls;
	NpcClock clock;
	float pending, accumulatedDamage, scan, retry;
	bool requested, joined, shipWake, finished;
	Vector3 AimPoint => target.IsValid() ? ImperialTargets.Center( target ) : WorldPosition;
	internal override bool CombatReady => State is not (1 or 10 or 3 or 4 or 11) && Health > 0 &&
		(Standalone || Encounter.IsValid() && Encounter.CombatPlayer.IsValid());

	protected override void OnStart()
	{
		if ( !MountedNpc.IsGameplay( Scene ) ) return;
		BindActor();
	}

	void BindActor()
	{
		if ( Role == ActorRole.Pending ) return;
		if ( Standalone )
		{
			hatch = GetComponentInParent<GallHatch>();
			bank = GallBank.Current( Ship );
			source = bank?.Actor;
		}
		else source = EchoBase.GallBoss( Ship );
		if ( source == null ) { if ( Networking.IsHost ) GameObject.Destroy(); return; }
		if ( Standalone && GetComponent<ModelRenderer>( true ) is {} preview ) preview.Enabled = false;
		if ( Ship )
		{
			joints = new GameObject[source.Pieces.Length];
			for ( int i = 0; i < joints.Length; ++i )
			{
				var piece = joints[i] = new GameObject( GameObject, true, $"Slave I {i}" );
				piece.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
				piece.AddComponent<ModelRenderer>().Model = source.Pieces[i];
			}
			PoseShip( 0 );
		}
		else
		{
			joints = source.Rig.Attach( GameObject, true );
			PoseFett( 0 );
		}
		hulls = new HullCollider[source.Zones.Length];
		for ( int i = 0; i < hulls.Length; ++i )
		{
			var spec = source.Zones[i];
			var obj = GameObject;
			if ( Ship )
			{
				obj = new GameObject( GameObject, true, $"Slave I EShd {i}" );
				obj.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
				obj.Tags.Add( "boss" );
				var zone = obj.AddComponent<GallZone>();
				zone.Owner = this;
				zone.Index = i;
			}
			var hull = hulls[i] = obj.GetComponent<HullCollider>( true ) ?? obj.AddComponent<HullCollider>( false );
			hull.Type = HullCollider.PrimitiveType.Cylinder;
			hull.Radius = spec.Radius * Unit;
			hull.Height = spec.Height * Unit;
			hull.Center = spec.Base * Unit + Vector3.Up * (.5f * hull.Height);
			hull.Enabled = true;
		}
		if ( !Networking.IsHost ) return;
		if ( Standalone )
		{
			Encounter = EchoEncounter.Join( this, null );
			if ( Encounter.IsValid() ) { joined = true; Encounter.MenuBosses++; }
			menuHome = WorldPosition;
			requested = true;
		}
		if ( !Encounter.IsValid() ) { GameObject.Destroy(); return; }
		Health = MaxHealth = 1000;
		RegisterActor( Ship ? 0 : 3 * Unit );
	}

	internal void Activate( int index )
	{
		if ( source?.ObjectIndex == index && !Standalone ) requested = true;
	}

	void FettRelay()
	{
		if ( !Standalone ) Encounter.TroopDied( source.Death );
	}

	void Finish()
	{
		if ( finished ) return;
		finished = true;
		State = 4;
		if ( !Standalone && !Ship && Encounter.Slave.IsValid() ) Encounter.Slave.shipWake = true;
		if ( hatch.IsValid() ) hatch.Release( this );
		GameObject.Destroy();
	}

	void IDamageable.OnDamage( in DamageInfo hit ) => Shot( -1, hit );

	internal void Shot( int zone, in DamageInfo hit )
	{
		if ( !Networking.IsHost || !CombatReady || !float.IsFinite( hit.Damage ) ||
			hit.Damage <= 0 || hit.Attacker == GameObject ) return;
		Encounter.HitEffect( hit );
		BossHud.Hit( this, hit );
		// 46347C, 46358D and 463796. Only one hit survives each update.
		float damage = Ship ? hit.Damage * .35f * (zone switch
		{
			1 or 2 => 1.5f, 4 or 5 or 6 => 2, _ => 1
		}) : hit.Damage;
		if ( Ship ) HurtShip( damage );
		else HurtFett( damage );
		if ( Standalone && !target.IsValid() && hit.Attacker.IsValid() &&
			hit.Attacker.GetComponentInParent<IDamageable>() is Component attacker && MenuEnemy( attacker ) )
			Remember( attacker );
		pending = Math.Max( damage, pending );
	}

	protected override void BeginPcDeath()
	{
		if ( hulls == null ) return;
		if ( hatch.IsValid() ) hatch.Opening( this );
		foreach ( var hull in hulls ) hull.Enabled = false;
		if ( Ship )
		{
			if ( !Standalone ) Encounter.TroopDied( source.Death );
			KillShip();
		}
		else KillFett();
	}

	NpcFx.Channel engine;
	int smokeDelay;

	// 459EBE..459FF4 and Fett's clip-4 and airborne engine requests.
	void UpdateEngine()
	{
		int id = -1;
		float pitch = 1;
		if ( Ship )
		{
			if ( State == 9 ) id = 33;
			if ( State is 0 or 11 ) id = 37;
			if ( State == 11 ) pitch = Game.Random.Float( .2f, 1.5f );
		}
		else if ( State is 9 or 12 or 13 || State is 0 or 5 or 6 && FettClip == 4 )
		{
			id = 37;
			pitch = State switch { 9 => 1.2f, 13 => .5f, _ => 1 };
		}
		engine.Update( id, WorldPosition, pitch, 15000 );
		if ( !Ship && State == 5 && FlameActive )
			flameAudio.Update( 33, WorldPosition + WorldRotation * new Vector3( -1.5f, .5f, 4.5f ) * Unit, .2f, 22000 );
		else flameAudio.Stop();
	}

	// 45EE98 and 45FE46. Both Gall roles use the DATA15 presentation.
	void DamageEffects()
	{
		if ( smokeDelay > 0 ) smokeDelay--;
		float ratio = Math.Max( 0, Health / MaxHealth );
		if ( State is 1 or 4 or 10 || ratio >= (Ship ? .75f : .5f) ||
			!Ship && smokeDelay > 0 || Game.Random.Float() < ratio ) return;
		smokeDelay = 11;
		var offset = Ship ? NpcFx.Scatter( 5, 15 ) :
			NpcFx.Scatter( .5f, 1 ) + Vector3.Up * (4 * Unit);
		var point = WorldPosition + WorldRotation * offset;
		if ( ratio < .25f && Game.Random.Float() > .7f && State != 2 )
		{
			if ( Ship ) NpcFx.Emit( this, point, Game.Random.Float( 10, 12 ), 0 );
			else NpcFx.Emit( this, point, 2.5f, 1, tint: NpcFx.Gray( 255, 170 ), fade: .75f );
			return;
		}
		var tint = NpcFx.Gray( (int)(ratio * 10), (int)(((Ship ? 1 : .75f) - ratio) * 255) );
		NpcFx.Emit( this, point, (Ship ? 10 : 2) + Game.Random.Float() * (Ship ? 2 : 1),
			2 + Game.Random.Float(), tint: tint, fade: .85f );
	}

	void StepBoss()
	{
		bool present = Standalone || Encounter.CombatPlayer.IsValid();
		if ( requested && present )
		{
			requested = false;
			if ( Ship ) BeginShip();
			else BeginFett();
		}
		if ( shipWake && present && State == 10 )
		{
			shipWake = false;
			ShipWake();
		}
		if ( State == 1 || finished ) return;
		if ( !Ship && accumulatedDamage > 0 ) accumulatedDamage -= 2;
		if ( pending > 0 )
		{
			float damage = Math.Min( 30, pending );
			accumulatedDamage += damage;
			HitPoints = HitPoints - damage < 1 ? 0 : HitPoints - damage;
		}
		if ( Standalone && Health > 0 ) SenseMenu();
		else if ( !present ) target = null;
		else if ( Health > 0 && (scan -= Step) <= 0 )
		{
			scan = .2f;
			target = ImperialTargets.Nearest( this, WorldPosition + Vector3.Up * EyeHeight,
				Vector3.Zero, -1, float.MaxValue, true, true );
		}
		if ( target.IsValid() && !ImperialTargets.Hostile( target, this ) ) target = null;
		if ( !Ship && (!present || !target.IsValid()) ) StopFettSound();
		if ( present || Health <= 0 )
		{
			DamageEffects();
			if ( Ship ) TickShip( Step );
			else TickFett( Step );
		}
		pending = 0;
	}

	protected override void OnFixedUpdate()
	{
		if ( source == null && !Networking.IsHost ) BindActor();
		if ( source == null || finished ) return;
		if ( !Networking.IsHost && Health <= 0 && hulls != null )
			foreach ( var hull in hulls )
				if ( hull.IsValid() && hull.Enabled ) hull.Enabled = false;
		if ( Standalone && bank.Actor == null && Time.Now >= retry )
		{
			retry = Time.Now + 1;
			if ( !Ship ) StopFettSound();
			var next = GallBank.Current( Ship );
			if ( next?.Actor is {} data && System.Linq.Enumerable.SequenceEqual( data.Zones, source.Zones ) &&
				(Ship || source.Rig.Rebind( data.Rig, joints )) )
			{
				if ( Ship )
					for ( int i = 0; i < joints.Length; ++i )
						joints[i].GetComponent<ModelRenderer>().Model = data.Pieces[i];
				bank = next;
				source = data;
				if ( Encounter.IsValid() && Networking.IsHost ) Encounter.RefreshShots();
			}
		}
		if ( Networking.IsHost )
		{
			if ( !Encounter.IsValid() ) { engine.Stop(); StopFettSound(); return; }
			int steps = clock.Steps( Time.Delta );
			for ( int i = 0; i < steps && !finished; ++i ) StepBoss();
		}
		if ( finished || State == 1 || Standalone && Ship && bank.Actor == null ) { engine.Stop(); return; }
		UpdateEngine();
		if ( Ship ) PoseShip( Time.Delta );
		else PoseFett( Time.Delta );
	}

	protected override void OnDisabled()
	{
		engine.Stop();
		StopFettSound();
		if ( Standalone )
		{
			target = null;
			radio = default;
			supporting = false;
			scan = memory = diversion = patrolTime = 0;
		}
		base.OnDisabled();
	}

	protected override void OnDestroy()
	{
		engine.Stop();
		if ( joined && Encounter.IsValid() ) Encounter.MenuBosses--;
		if ( !Ship ) StopFettSound();
		base.OnDestroy();
		Encounter = null;
		source = null;
		bank = null;
		hatch = null;
		joints = null;
		hulls = null;
		target = null;
	}
}

public sealed class GallZone : Component, Component.IDamageable
{
	internal GallBoss Owner;
	internal int Index;
	public float Health => Owner.IsValid() ? Owner.Health : 0;
	public float MaxHealth => 1000;
	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( Owner.IsValid() ) Owner.Shot( Index, hit );
	}
}
