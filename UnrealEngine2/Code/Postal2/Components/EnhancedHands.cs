using Sandbox;
using Sandbox.Physics;
using Sandbox.Rendering;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class EnhancedHands : Hands
{
	[Property] public float Reach { get; set; }
	[Property] public float HoldDistance { get; set; }
	[Property] public float ThrowStrength { get; set; }
	[Property] public float ThrowForce { get; set; }
	[Property] public float ThrowDuration { get; set; }

	[Property] public float RagdollDistance { get; set; }
	[Property] public float RagdollSpring { get; set; }
	[Property] public float RagdollThrowForce { get; set; }
	[Property] public float RagdollThrowDuration { get; set; }

	[Property] public Color ChargeColor { get; set; }
	[Property] public SoundEvent ThrowSound { get; set; }

	Rigidbody held, thrown;
	PhysicsBody anchor;
	Sandbox.Physics.ControlJoint joint;
	Vector3 throwDirection;
	TimeSince chargeTime;
	float pushRemaining, pushForce;
	bool holdingRagdoll;
	bool charging;

	public override void PrimaryAttack()
	{
		if ( Networking.IsActive ) { base.PrimaryAttack(); return; }
		if ( charging ) return;
		if ( holdingRagdoll || joint is not null ) { Release(); return; }

		var hit = BulletTrace( AimRay, Reach, 0 ).Run();
		var model = hit.GameObject?.GetComponentInParent<ModelPhysics>();
		if ( model.IsValid() && model.GameObject.Tags.Has( "ragdoll" ) )
		{
			var root = model.GetComponentInChildren<Rigidbody>( true, true );
			if ( root.IsValid() && root.MotionEnabled )
			{
				held = root;
				holdingRagdoll = true;
			}
			return;
		}

		var body = hit.GameObject?.GetComponentInParent<Rigidbody>();
		if ( !body.IsValid() || !body.MotionEnabled || body.Joints.Count > 0
			|| body.GetComponentInParent<Prop>()?.IsExplosive == true ) return;

		held = body;
		var physics = body.PhysicsBody;
		anchor = new PhysicsBody( physics.World ) { BodyType = PhysicsBodyType.Keyframed, Position = physics.MassCenter };
		joint = PhysicsJoint.CreateControl( new PhysicsPoint( anchor ), new PhysicsPoint( physics, physics.LocalMassCenter ) );
		joint.LinearSpring = new PhysicsSpring( 12, 1 );
	}

	public override bool CanSecondaryAttack() => Networking.IsActive ? base.CanSecondaryAttack() : held.IsValid() && !charging;
	public override void SecondaryAttack()
	{
		if ( Networking.IsActive ) { base.SecondaryAttack(); return; }
		if ( !held.IsValid() || charging ) return;
		charging = true;
		chargeTime = 0;
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( holdingRagdoll || joint is not null )
		{
			if ( !held.IsValid() || !IsActive || !IsHeld ) Release();
			else
			{
				if ( holdingRagdoll )
					held.ApplyImpulse( (AimRay.Position + AimRay.Forward * RagdollDistance - held.WorldPosition) * RagdollSpring );
				else anchor.Position = AimRay.Position + AimRay.Forward * HoldDistance;
				if ( charging && (chargeTime >= 1 || !Input.Down( "attack2" )) )
				{
					if ( ThrowSound is not null ) Sound.Play( ThrowSound, AimRay.Position );
					thrown = held;
					throwDirection = AimRay.Forward;
					pushForce = holdingRagdoll ? RagdollThrowForce : ThrowForce;
					pushRemaining = holdingRagdoll ? RagdollThrowDuration : ThrowDuration;
					float charge = ((float)chargeTime).Clamp( 0, 1 );
					if ( !holdingRagdoll ) thrown.ApplyImpulse( throwDirection * ThrowStrength * (charge > 0 ? 2 * charge : 1) );
					Release();
				}
			}
		}
		if ( thrown.IsValid() )
		{
			// Retail checks the elapsed time at the end of each step before pushing.
			pushRemaining -= Time.Delta;
			if ( pushRemaining > 0 ) thrown.ApplyForce( throwDirection * pushForce );
			else thrown = null;
		}
	}

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		base.DrawHud( painter, crosshair );
		if ( !charging ) return;

		var bounds = painter.Bounds;
		var bar = new Rect( bounds.Left + bounds.Width * 0.375f, bounds.Top + bounds.Height * 0.8f, bounds.Width * 0.25f, bounds.Height * 0.05f );
		using var scope = painter.Scope();
		painter.Stroke = Stroke.None;
		painter.Fill = Color.Black.WithAlpha( ChargeColor.a * 0.75f );
		painter.Rect( bar );
		bar = bar.Shrink( 2 );
		bar.Width *= ((float)chargeTime).Clamp( 0, 1 );
		painter.Fill = ChargeColor;
		painter.Rect( bar );
	}

	void Release()
	{
		joint?.Remove();
		joint = null;
		anchor?.Remove();
		anchor = null;
		held = null;
		holdingRagdoll = false;
		charging = false;
	}

	protected override void OnHolstered()
	{
		Release();
		base.OnHolstered();
	}

	protected override void OnDestroy()
	{
		Release();
		base.OnDestroy();
	}
}
