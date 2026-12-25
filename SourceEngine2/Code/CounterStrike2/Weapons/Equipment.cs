using Sandbox;
using System;
using System.Linq;
using static SourceEngine2.CounterStrike2.WeaponModel;

namespace SourceEngine2.CounterStrike2;

public sealed class Equipment : Weapon, PlayerController.IEvents
{
	[Property] public string Kind { get; set; }
	[Property] public float Healing { get; set; }
	[Property] public float ThrowSpeed { get; set; }
	[Property] public GameObject Projectile { get; set; }
	[Property] public float UseTime { get; set; }

	[Property] public float OverhandTime { get; set; }
	[Property] public float UnderhandTime { get; set; }

	[Property] public string HeldEffect { get; set; }
	[Property] public string HeldAttachment { get; set; }
	[Property] public float HeldDelay { get; set; }

	TimeUntil? igniteAt;
	GameObject flame;

	const float ReleaseTime = 0.1f;
	bool Grenade => ThrowSpeed > 0;
	TimeUntil? ready;
	float strength;
	bool released;
	TimeUntil? useAt;

	bool CanPlant => Kind != "c4" || BombSite.CanPlant( Owner, out _ );

	void PlayerController.IEvents.PreInput()
	{
		if ( Kind != "c4" || !IsActive || !ready.HasValue ) return;
		Input.AnalogMove = Vector3.Zero;
		Input.Clear( "jump" );
	}

	public override bool CanPrimaryAttack() => !ready.HasValue && CanPlant && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => Grenade && CanPrimaryAttack() && base.CanSecondaryAttack();
	public override void SecondaryAttack() => StartUse( 0 );
	public override void PrimaryAttack() => StartUse( 1 );

	void StartUse( float power )
	{
		BeginUse();
		ready = UseTime;
		released = false;
		if ( Grenade ) SetStrength( power );
		PlayUse( Grenade ? Gesture.PullPin : Kind == "c4" ? Gesture.Plant : Gesture.Shoot );
	}

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		base.DrawCrosshair( painter, center );
		if ( Grenade && !released && ready is { } time && UseTime - (float)time >= 2 )
			Crosshair.DrawGuides( painter, center, Scene.Camera.ScreenRect.Size );
	}

	void SetStrength( float power )
	{
		strength = power;
		if ( View is not { } view ) return;
		view.Arms.Animation.Parameters.TrySet( "attack_throw_strength", power );
		view.Renderer.Animation.Parameters.TrySet( "attack_throw_strength", power );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void PlayUse( Gesture action )
	{
		PendingGesture = action;
		if ( action == Gesture.PullPin && !Application.IsHeadless && !string.IsNullOrEmpty( HeldEffect ) ) igniteAt = HeldDelay;
		if ( action == Gesture.Cancel ) Extinguish();
		View?.Play( action switch
		{
			Gesture.PullPin => "pullpin", Gesture.Plant => "plant", Gesture.Shoot => "inject",
			Gesture.Throw => "throw_overhand", Gesture.Toss => "throw_underhand", _ => "idle"
		} );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( igniteAt is not { } delay || delay > 0 ) return;
		if ( WeaponModel?.Renderer is not { } renderer ) return;
		if ( renderer.GetAttachmentObject( HeldAttachment ) is not { } attachment ) return;
		if ( flame.IsValid() && flame.Parent == attachment ) return;
		if ( Particle( HeldEffect ) is not { } prefab )
		{
			igniteAt = null;
			return;
		}
		flame?.Destroy();
		flame = Spawn( prefab, global::Transform.Zero, attachment, 0 );
	}

	void Extinguish()
	{
		igniteAt = null;
		flame?.Destroy();
		flame = null;
	}

	protected override void Think()
	{
		base.Think();
		if ( ready is not { } time ) return;
		if ( Kind == "c4" && (!Input.Down( "attack1" ) || !CanPlant) )
		{
			Cancel();
			return;
		}
		if ( Grenade && !released )
		{
			var primary = Input.Down( "attack1" );
			var secondary = Input.Down( "attack2" );
			if ( primary || secondary )
			{
				float next = primary && secondary ? 0.5f : primary ? 1 : 0;
				if ( next != strength ) SetStrength( next );
				return;
			}
			if ( time > 0 ) return;
			released = true;
			ready = ReleaseTime;
			PlayUse( strength < 0.5f ? Gesture.Toss : Gesture.Throw );
			return;
		}
		if ( time > 0 ) return;
		ready = null;
		SetNextFire( DeployTime + FollowThrough( strength ) );
		Use( strength );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void BeginUse()
	{
		if ( IsActive && CanPlant && HasPrimaryAmmo() ) useAt = UseTime;
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void StopUse() => useAt = null;

	void Cancel()
	{
		if ( ready.HasValue )
		{
			StopUse();
			PlayUse( Gesture.Cancel );
		}
		ready = null;
	}

	protected override void OnHolstered()
	{
		Extinguish();
		if ( Networking.IsHost ) useAt = null;
		Cancel();
		base.OnHolstered();
	}

	float FollowThrough( float power ) => Math.Max( 0, (power < 0.5f ? UnderhandTime : OverhandTime) - ReleaseTime );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowGrenade( bool show )
	{
		if ( !show ) Extinguish();
		if ( View is { } view )
		{
			view.Renderer.Enabled = show;
			if ( show ) view.OnDeploy();
			else view.StopLoop();
		}
		if ( WorldModel?.GetComponent<WeaponModel>() is { } world ) world.Renderer.Enabled = show;
		if ( show ) PendingGesture = Gesture.Draw;
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	async void Use( float power )
	{
		if ( useAt is not { } timer || timer > Time.Delta ) return;
		useAt = null;
		BombSite site = null;
		if ( Kind == "c4" && !BombSite.CanPlant( Owner, out site ) ) return;
		if ( !Inventory.IsValid() || Inventory.ActiveItem != this || !Owner.IsValid() || !HasPrimaryAmmo() || !float.IsFinite( power ) ) return;
		if ( Kind == "healthshot" )
		{
			var health = Owner.GetComponents<IDamageable>().FirstOrDefault( h => h.MaxHealth > 0 );
			if ( health is null || health.Health <= 0 || !TakePrimaryAmmo() ) return;
			health.Health = Math.Min( health.MaxHealth, health.Health + Healing );
		}
		else
		{
			if ( !Projectile.IsValid() ) return;
			var eye = Owner.EyeTransform;
			var angles = eye.Rotation.Angles();
			angles.pitch -= (90 - MathF.Abs( angles.pitch )) * (10f / 90);
			var direction = angles.Forward;
			var start = eye.Position + Vector3.Down * (12 * (1 - power.Clamp( 0, 1 )));
			var trace = Scene.Trace.Ray( start, Grenade ? start + direction * 22 : start + Vector3.Down * 96 )
				.IgnoreGameObjectHierarchy( Owner.GameObject ).WithoutTags( "trigger", "playerclip" );
			var hit = (Grenade ? trace.Size( CounterStrike2.Projectile.Hull ) : trace).Run();
			if ( hit.StartedSolid || (!Grenade && (!hit.Hit || hit.Normal.z < 0.7f)) || !TakePrimaryAmmo() ) return;
			var rotation = Rotation.FromYaw( angles.yaw );
			var position = hit.EndPosition;
			if ( Grenade ) position -= direction * 6;
			else
			{
				rotation = Rotation.FromToRotation( Vector3.Up, hit.Normal ) * rotation;
				position -= hit.Normal * Projectile.GetComponent<ModelRenderer>( true ).Model.Bounds.Mins.z;
			}
			var obj = Projectile.Clone( new CloneConfig { Transform = new Transform( position, rotation ), StartEnabled = false } );
			var projectile = obj.GetComponent<Projectile>( true );
			projectile.Attacker = Owner.GameObject;
			projectile.Site = site;
			if ( Kind == "decoy" )
			{
				var gun = Inventory.Items.OfType<Firearm>().Where( g => !g.Taser ).MaxBy( g => g.PreferredSlot );
				if ( gun is not null ) projectile.Decoy = gun.Decoy;
			}
			if ( Grenade )
			{
				var speed = ThrowSpeed * 0.9f * float.Lerp( 0.3f, 1, power.Clamp( 0, 1 ) );
				projectile.Launch( direction * speed + Owner.Velocity * 1.25f );
			}
			obj.Enabled = true;
			obj.NetworkSpawn();
		}
		if ( Grenade )
		{
			// Only the grenade leaves the hand at release. Keep the arms through the end of the throw.
			var inventory = Inventory;
			if ( !HasPrimaryAmmo() ) CanBeDropped = false;
			ShowGrenade( false );
			await GameTask.DelaySeconds( FollowThrough( power ) );
			if ( !IsValid || !inventory.IsValid() || Inventory != inventory ) return;
			if ( IsActive && HasPrimaryAmmo() ) ShowGrenade( true );
		}
		if ( !HasPrimaryAmmo() ) Inventory.Remove( this );
	}
}
