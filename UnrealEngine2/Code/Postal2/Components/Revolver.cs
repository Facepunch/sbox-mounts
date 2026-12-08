using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class Revolver : DualFirearm, Component.IDamageable.IEvents
{
	[Property] public int MaximumExecutionLevel { get; set; }
	[Property] public int ExecutionKillGain { get; set; }
	[Property] public Color ExecutionBarColor { get; set; }
	[Sync( SyncFlags.FromHost )] public int ExecutionLevel { get; private set; }

	[Property] public SoundEvent ExecutionSound { get; set; }
	[Property] public int ExecutionCost { get; set; }
	[Property] public float ExecutionAimTime { get; set; }
	[Property] public float ExecutionDamageMultiplier { get; set; }
	[Property] public Texture ExecutionReticle { get; set; }
	[Sync] bool marking { get; set; }
	[Sync( SyncFlags.FromHost )] NetList<BaseNpc> marks { get; set; } = new();
	TimeUntil? nextExecution;
	BaseNpc aimTarget;
	Vector3 aimStart, aimPoint;
	TimeUntil? aimEnd;

	public override bool CanPrimaryAttack() => !marking && marks.Count == 0 && base.CanPrimaryAttack();
	protected override bool CanUseSingleWeaponAlternate => ExecutionLevel >= ExecutionCost;
	public override bool CanSecondaryAttack() => !marking && marks.Count == 0 && base.CanSecondaryAttack();
	public override void SecondaryAttack()
	{
		if ( Powered ) base.SecondaryAttack();
		else marking = true;
	}

	protected override void Think()
	{
		base.Think();
		if ( marking && !Input.Down( "attack2" ) ) marking = false;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !IsActive || Holder is not PlayerController player ) return;
		if ( !IsProxy && aimEnd is { } remaining )
		{
			if ( aimTarget.IsValid() ) aimPoint = BaseNpc.CalculateEyePosition( aimTarget.GameObject );
			float fraction = (1 - (float)remaining / ExecutionAimTime).Clamp( 0, 1 );
			var look = Vector3.Lerp( aimStart, aimPoint, fraction ) - player.EyePosition;
			if ( look.LengthSquared > 0 ) player.EyeAngles = Rotation.LookAt( look ).Angles();
			if ( remaining <= 0 ) aimEnd = null;
		}
		if ( !Networking.IsHost ) return;
		if ( marking )
		{
			if ( ExecutionLevel < ExecutionCost || marks.Count >= Ammo1 ) return;
			var eye = player.EyeTransform;
			var hit = ExecutionTrace( new Ray( eye.Position, eye.Rotation.Forward ), 8192 * Units.InchesPerUnit );
			var npc = hit.GameObject?.GetComponentInParent<BaseNpc>();
			if ( npc is not { Health: > 0 } || marks.Contains( npc ) ) return;
			marks.Add( npc );
			ExecutionLevel -= ExecutionCost;
			return;
		}
		if ( marks.Count == 0 ) return;
		if ( nextExecution is null )
		{
			nextExecution = ExecutionAimTime;
			AimAtMark( player.EyePosition + player.EyeTransform.Rotation.Forward * (256 * Units.InchesPerUnit), marks[marks.Count - 1] );
		}
		if ( nextExecution.Value > 0 ) return;
		var target = marks[marks.Count - 1];
		marks.RemoveAt( marks.Count - 1 );
		nextExecution = marks.Count > 0 ? (TimeUntil)ExecutionAimTime : null;
		if ( marks.Count > 0 )
		{
			var start = target.IsValid() ? BaseNpc.CalculateEyePosition( target.GameObject ) : player.EyePosition + player.EyeTransform.Rotation.Forward * (256 * Units.InchesPerUnit);
			AimAtMark( start, marks[marks.Count - 1] );
		}
		if ( !target.IsValid() || target.Health <= 0 || !TakePrimaryAmmo() ) return;
		var origin = AimRay.Position;
		var direction = (BaseNpc.CalculateEyePosition( target.GameObject ) - origin).Normal;
		var shot = ExecutionTrace( new Ray( origin, direction ), Ballistics.Range );
		var damage = Ballistics.Damage * ExecutionDamageMultiplier;
		if ( shot.GameObject?.GetComponentInParent<BaseNpc>() is { } victim ) damage = System.Math.Max( damage, victim.Health );
		ShootBullet( shot, damage, Ballistics.Force, ["bullet", "execution"] );
		PlayExecution( new ShotEffect( shot.EndPosition, shot.Hit, shot.Normal, shot.GameObject, shot.Surface, origin, NoEvents: true ), CatAttached );
		if ( CatAttached ) ConsumeCatShot( alternate: true );
	}

	[Rpc.Owner( NetFlags.HostOnly )]
	void AimAtMark( Vector3 start, BaseNpc target )
	{
		aimStart = start;
		aimTarget = target;
		aimPoint = target.IsValid() ? BaseNpc.CalculateEyePosition( target.GameObject ) : start;
		aimEnd = ExecutionAimTime;
	}

	SceneTraceResult ExecutionTrace( Ray ray, float range ) => Scene.Trace.Ray( ray, range )
		.IgnoreGameObjectHierarchy( Attacker ).WithoutTags( "trigger", "playerclip" ).UseHitboxes().Run();

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayExecution( ShotEffect shot, bool silenced )
	{
		OnShootEffects( shot );
		if ( WeaponModel is FirearmView view ) view.Renderer.Animation.Parameters.TryTrigger( "b_attack2" );
		if ( silenced ) return;

		PostWeaponEvent( WeaponEvents.Attack );
		if ( Application.IsDedicatedServer ) return;
		if ( WeaponModel is FirearmView muzzle ) muzzle.PlayMuzzleFlash();
		else WeaponModel?.OnAttack( shot.HitPosition, shot.Origin );
		if ( GameObject.PlaySound( ExecutionSound ) is { } sound && sound.IsValid() && Network.IsOwner )
			sound.SpacialBlend = 0;
	}

	protected override void OnHolstered()
	{
		if ( !IsProxy ) marking = false;
		if ( Networking.IsHost ) marks.Clear();
		aimEnd = null;
		aimTarget = null;
		nextExecution = null;
		base.OnHolstered();
	}

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		base.DrawHud( painter, crosshair );
		var bounds = painter.Bounds;
		if ( ExecutionReticle is { IsError: false } && Scene.Camera is { } camera )
		{
			float scale = bounds.Height / 768;
			foreach ( var target in marks )
			{
				if ( !target.IsValid() ) continue;
				var point = camera.PointToScreenPixels( BaseNpc.CalculateEyePosition( target.GameObject ), out var behind );
				if ( !behind ) painter.Texture( ExecutionReticle, new Rect( point - Vector2.One * (32 * scale),
					new Vector2( ExecutionReticle.Width, ExecutionReticle.Height ) * scale ), Color.White.WithAlpha( 200f / 255 ) );
			}
		}
		var width = bounds.Width / 8;
		var bar = new Rect( bounds.Center.x - width / 2, bounds.Top + bounds.Height * (8f / 9), width, bounds.Height / 40 );
		using var scope = painter.Scope();
		painter.Stroke = Stroke.None;
		painter.Fill = Color.Black.WithAlpha( ExecutionBarColor.a );
		painter.Rect( bar );
		if ( ExecutionLevel <= 0 || MaximumExecutionLevel <= 0 ) return;
		bar = bar.Shrink( 2 );
		bar.Width *= (float)ExecutionLevel / MaximumExecutionLevel;
		painter.Fill = ExecutionBarColor;
		painter.Rect( bar );
	}

	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent death )
	{
		if ( death.DamageInfo.Weapon != GameObject || death.DamageInfo.Tags.Has( "execution" ) ) return;
		if ( death.Victim.GetComponent<BaseNpc>() is null && death.Victim.GetComponent<PlayerController>() is null ) return;
		ExecutionLevel = System.Math.Min( MaximumExecutionLevel, ExecutionLevel + ExecutionKillGain );
	}
}
