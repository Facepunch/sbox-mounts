using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

// PC Gun! variants 0x409 and 0x42d. The active barrel rotates independently of the tripod.
[Title( "Echo Base Tripod Cannon" )]
public sealed class EchoTripod : MountedNpc, Component.IDamageable
{
	const float S = PcMeshes.Scale;
	TripodBank bank;
	LevelData.Tripod Rig => bank != null ? bank.Rig : Level == 14 ? EchoBase.Gun( Retracting, Campaign ) : null;
	[Property, Sync( SyncFlags.FromHost )] public bool Retracting { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public int Level { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public bool Campaign { get; set; }
	[Sync( SyncFlags.FromHost )] float Extension { get; set; }
	[Sync( SyncFlags.FromHost )] float Slide { get; set; }
	int phase = 1;
	EchoEncounter encounter;
	ModelRenderer barrel;
	HullCollider hull;
	Component target;
	float timer;
	float retryAt;
	bool sleeping = true;
	[Property, Sync( SyncFlags.FromHost )] public bool MapPlaced { get; set; }
	public EchoEncounter MapEncounter { get; set; }
	// Keep the authored scene link for loading. Local map roots have no network identity.
	[Property] public EchoEncounter SourceMapEncounter { get => GameObject.Network.Active ? null : MapEncounter; set => MapEncounter = value; }
	internal override bool CombatReady => !MapPlaced || !sleeping && MapEncounter.IsValid() && MapEncounter.CombatPlayer.IsValid();
	[Property] public float InitialDelay { get; set; }
	[Sync( SyncFlags.FromHost )] float Yaw { get; set; }
	[Sync( SyncFlags.FromHost )] float Pitch { get; set; }
	internal int Shots { get; private set; }

	protected override void OnStart()
	{
		if ( Scene.IsEditor ) return;
		BindGun();
	}

	void BindGun()
	{
		if ( MapPlaced && Level == 0 ) return;
		if ( Level != 14 ) bank = TripodBank.Current();
		if ( Rig == null ) { if ( Networking.IsHost ) GameObject.Destroy(); return; }
		var frame = GetComponent<ModelRenderer>();
		if ( !frame.IsValid() ) return;
		frame.Model = Rig.Frame;
		var gun = new GameObject( GameObject, true, "Tripod barrel" );
		gun.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		barrel = gun.AddComponent<ModelRenderer>();
		barrel.Model = Rig.Barrel;
		hull = GameObject.GetComponent<HullCollider>( true ) ?? GameObject.AddComponent<HullCollider>( false );
		hull.Type = HullCollider.PrimitiveType.Cylinder;
		hull.Radius = (Retracting ? 2.5f : 3)*S;
		hull.Height = (Retracting ? 8 : 6)*S;
		hull.Center = Vector3.Up * ((Retracting ? 1 : 2)*S);
		hull.Enabled = true;
		if ( !Networking.IsHost ) return;
		encounter = MapPlaced ? MapEncounter : EchoEncounter.Join( this, null );
		if ( !encounter.IsValid() ) { GameObject.Destroy(); return; }
		if ( !MapPlaced ) encounter.MenuGuns++;
		Health = MaxHealth = Rig.Hp;
		timer = MapPlaced ? InitialDelay : Rig.Delay;
		RegisterActor( Rig.Height );
	}

	void Release()
	{
		if ( encounter.IsValid() && !MapPlaced ) encounter.MenuGuns--;
		report = default;
		encounter = null;
		target = null;
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || !encounter.IsValid() || Health <= 0 || !float.IsFinite(hit.Damage) ||
			hit.Damage<=0 || (hit.Attacker.IsValid() && (hit.Attacker.GetComponentInParent<EchoTripod>().IsValid() || hit.Attacker.GetComponentInParent<CityGun>().IsValid())) ) return;
		var normal = (hit.Origin - hit.Position).Normal;
		NpcFx.Emit( this, hit.Position, 4 + Game.Random.Float(), 0, normal: normal );
		NpcFx.SoundAt( this, 32, WorldPosition, 1, 30000 );
		// 4955E2 truncates remaining HP to integer after each hit.
		Health = Math.Max( 0, (int)(Health-hit.Damage) );
	}

	protected override void BeginPcDeath()
	{
		hull.Enabled = false;
		barrel.Enabled = false;
		encounter.Play( EchoEncounter.Cue.TripodDeath, WorldPosition );
		Release();
	}

	protected override void OnFixedUpdate()
	{
		if ( barrel == null && MapPlaced && !Networking.IsHost ) BindGun();
		if ( !barrel.IsValid() || bank == null && Rig == null ) return;
		if ( Rig == null )
		{
			if ( Time.Now < retryAt ) return;
			retryAt = Time.Now + 1;
			var next = TripodBank.Current();
			if ( next == null ) return;
			bank = next;
			GetComponent<ModelRenderer>().Model = Rig.Frame;
			barrel.Model = Rig.Barrel;
			if ( Networking.IsHost && encounter.IsValid() ) encounter.RefreshShots();
		}
		barrel.Enabled = Health > 0;
		if ( hull.IsValid() && hull.Enabled != (Health > 0) ) hull.Enabled = Health > 0;
		if ( Health <= 0 ) return;
		if ( Networking.IsHost && encounter.IsValid() ) Track( Time.Delta );
		if ( Retracting ) barrel.LocalPosition = new Vector3( 0, Slide, Extension ) * S;
		barrel.LocalRotation = Rotation.FromYaw( Yaw ) * Rotation.FromRoll( Pitch );
	}

	bool CanTrack( float range )
	{
		if ( sleeping && timer > 0 ) return false;
		if ( !MapPlaced ) return true;
		// 494853..49493B tests Humn against the gun's authored range before
		// selecting a firing target. A nearby spawned NPC cannot replace Humn.
		var player = encounter.CombatPlayer;
		if ( !player.IsValid() || (sleeping && ImperialTargets.IgnorePlayers) || WorldPosition.Distance( player.WorldPosition ) > range )
		{
			timer = 1;
			sleeping = true;
			target = null;
			return false;
		}
		if ( !sleeping ) return true;
		sleeping = false;
		timer = 0;
		return false;
	}

	// 49494E..494A65 and 494AFF..494BD7. The pop-up mount cycles
	// through retract, wait, extend and fire independently of the tripod.
	bool Deployed()
	{
		switch ( phase )
		{
			case 1:
				Extension = Math.Max( -1, 3.26f + (timer - 1.2f) * (4.26f / 1.2f) );
				Slide = Math.Max( -.3f, Extension - 3.26f );
				Yaw = 180;
				Pitch = -89.9f;
				if ( timer <= 0 ) { phase = 0; timer = 1; }
				return false;
			case 0:
				Extension = -1;
				Slide = 0;
				Pitch = 89.9f;
				if ( timer <= 0 ) { phase = 2; timer = 2; }
				return false;
			case 2:
				Extension = (1.2f - timer) * (4.26f / 1.2f) - 1;
				Slide = Math.Min( .3f, 3.26f - Extension );
				if ( timer > 0 ) return false;
				phase = 3;
				timer = 1 + encounter.Roll();
				break;
		}
		Extension = 3.26f;
		Slide = 0;
		return true;
	}

	GroundContact report;

	internal void CheckContact( GroundContact incoming )
	{
		if ( MapPlaced || Rig == null || WorldPosition.Distance( incoming.Point ) > Rig.Range ) return;
		report = incoming;
		if ( sleeping ) timer = 0;
	}

	protected override void OnDisabled()
	{
		report = default;
		base.OnDisabled();
	}

	void Track( float dt )
	{
		timer -= dt;
		var rig = Rig;
		if ( !CanTrack( rig.Range ) ) return;
		if ( Retracting && !Deployed() ) return;
		var eye = WorldPosition + WorldRotation.Up * (rig.Height + Extension*S);
		bool informed = !MapPlaced && report.Current( this );
		if ( !ImperialTargets.Hostile( target, this ) || timer <= 0 )
		{
			target = null;
			if ( informed )
			{
				var seen = ImperialTargets.Center( report.Enemy );
				if ( (seen - eye).LengthSquared < rig.Range*rig.Range &&
					WorldPosition.Distance( report.Enemy.WorldPosition ) <= rig.Range &&
					EchoPursuit.Clear( this, eye, report.Enemy, seen ) ) target = report.Enemy;
			}
			target ??= ImperialTargets.Nearest( this, eye, Vector3.Zero, -1, rig.Range*rig.Range, true );
		}
		if ( !target.IsValid() || WorldPosition.Distance( target.WorldPosition ) > rig.Range )
		{
			target = null;
			timer = 1;
			sleeping = true;
			return;
		}
		if ( sleeping ) { sleeping = false; timer = 0; }
		Vector3 point = ImperialTargets.Center( target );
		if ( target.GetComponent<PlayerController>().IsValid() )
			point = target.WorldPosition + Vector3.Up * (4*S);
		if ( !MapPlaced && timer <= 0 && EchoPursuit.Clear( this, eye, target, point ) )
			GroundContact.Send( this, target, point );
		var dir = WorldRotation.Inverse * (point-eye).Normal;
		float goal = MathF.Atan2( -dir.x, dir.y ) * 180/MathF.PI;
		float elevation = MathF.Asin( Math.Clamp(dir.z,-1,1) ) * 180/MathF.PI;
		float change = (goal-Yaw+540)%360-180;
		Yaw += change*2*dt;
		Pitch += (elevation-Pitch)*2*dt;
		if ( timer >= 0 ) return;
		Yaw += (2*encounter.Roll()-1)*2.5f;
		Pitch += (2*encounter.Roll()-1)*2.5f;
		if ( Retracting ) { phase = 1; timer = 1.2f; }
		else timer = 1 + encounter.Roll();
		if ( goal == 180 || Math.Abs(elevation) >= 45 ) return;
		var aim = WorldRotation * Rotation.FromYaw( Yaw ) * Rotation.FromRoll( Pitch );
		var muzzle = eye + (aim.Up - WorldRotation.Up) * rig.Height;
		var hit = Scene.Trace.Ray( muzzle, muzzle + aim.Left*(1.5f*S) ).IgnoreGameObjectHierarchy( GameObject ).Run();
		if ( hit.Hit && !ImperialTargets.BelongsTo( hit.GameObject, target ) ) return;
		if ( !MapPlaced && !EchoPursuit.Clear( this, muzzle, target, muzzle + aim.Left * (point - muzzle).Length ) ) return;
		encounter.Fire( GameObject, muzzle, aim.Left, 325, 8, 22.5f );
		var sound = encounter.Play( EchoEncounter.Cue.Shot, WorldPosition );
		if ( sound != null ) sound.Pitch = (.7f + encounter.Roll()*.6f)*.25f;
		Shots++;
	}

	protected override void OnDestroy()
	{
		base.OnDestroy();
		Release();
		bank = null;
	}
}
