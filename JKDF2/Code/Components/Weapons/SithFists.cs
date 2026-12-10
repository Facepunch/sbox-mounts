using System;
using System.Collections.Generic;

namespace SithEngine;

[Title( "Fists" )]
[Category( "Sith Engine" )]
[Icon( "sports_mma" )]
[Library( "sith_weapon_fists" )]
public sealed class SithFists : SithWeapon
{
	// Frame lengths from FistVl.key (10 frames @ 15 FPS) and FistVr.key (9 frames @ 15 FPS).
	private const float LeftPunchDelay = 10f / 15f;
	private const float RightPunchDelay = 9f / 15f;

	// +punch template: range=0.15 JKU (+ 0.03 JKU forward FireProjectile offset), damage=20, force=50.
	private const float PunchReachJku = 0.18f;
	private const float PunchRadius = 6f;
	private const float PunchDamage = 20f;
	private const float PunchKnockbackSpeed = 125f;

	protected override string WeaponDisplayName => "Fists";
	protected override int WeaponSlot => 0;
	protected override int WeaponSlotOrder => 0;
	protected override string WeaponHoldType => WeaponHolds.Fists;
	protected override WeaponHandedness PreferredHandedness => WeaponHandedness.Both;
	protected override string ViewModel3do => "fistv.3do";
	protected override string WorldModel3do => null;
	protected override string PickupModel3do => "fistg.3do";

	protected override string AmmoResourcePath => null;
	protected override int WeaponStartingAmmo => 0;

	protected override float WeaponPrimaryDelay => LeftPunchDelay;
	protected override bool WeaponPrimaryAutomatic => true;
	protected override float WeaponSecondaryDelay => RightPunchDelay;
	protected override bool WeaponSecondaryAutomatic => true;
	protected override float WeaponDeployTime => 6f / 15f;

	protected override string MountSoundWav => null;
	protected override string DismountSoundWav => null;
	protected override string OutSoundWav => null;

	private bool _nextRight;

	public override bool HasSecondaryAmmo() => true;

	protected override void OnEquipped()
	{
		_nextRight = false;
		base.OnEquipped();
	}

	public override void PrimaryAttack()
	{
		PerformPunch();
	}

	public override void SecondaryAttack()
	{
		PerformPunch();
	}

	private void PerformPunch()
	{
		bool isRight = _nextRight;
		_nextRight = !_nextRight;

		SetNextFire( isRight ? RightPunchDelay : LeftPunchDelay );

		if ( !IsProxy )
		{
			NotifyFired();

			(ViewModel?.GetComponent<SithWeaponViewModel>())?.PlayClipWithFollowup( isRight ? "fire_right" : "fire_left" );
			OwnerCharacter?.PlayFistPunch( isRight );
		}

		var eye = Owner.IsValid() ? Owner.EyeTransform : WorldTransform;
		ExecutePunch( eye.Position, eye.Forward, isRight );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void ExecutePunch( Vector3 origin, Vector3 dir, bool isRight )
	{
		if ( !IsActive || !origin.IsFinite || !dir.IsFinite || dir.LengthSquared <= 1e-6f )
			return;

		if ( Owner.IsValid() && origin.Distance( Owner.EyePosition ) > 128f )
			return;

		float scale = ContentMount?.UnitScale ?? 400f;
		float reach = PunchReachJku * scale;
		var forward = dir.Normal;
		var ownerGo = Owner.IsValid() ? Owner.GameObject : GameObject;

		// Do not filter out "playercontroller": SithNpc capsule colliders carry that tag.
		var hit = Scene.Trace.Ray( origin, origin + forward * reach )
			.Radius( PunchRadius )
			.WithoutTags( "noclip" )
			.IgnoreGameObjectHierarchy( ownerGo )
			.Run();

		if ( hit.Hit && hit.GameObject.IsValid() )
		{
			foreach ( var target in hit.GameObject.Components.GetAll<Component.IDamageable>( FindMode.EverythingInSelfAndAncestors ) )
			{
				var info = new DamageInfo( PunchDamage, ownerGo, GameObject )
				{
					Position = hit.EndPosition
				};
				info.Tags.Add( "melee" );
				info.Tags.Add( "punch" );
				target.OnDamage( info );
			}

			var knockback = (forward + Vector3.Up * 0.2f).Normal * PunchKnockbackSpeed;
			if ( hit.GameObject.Components.GetInAncestorsOrSelf<PlayerController>() is { IsValid: true } pc && pc.Body.IsValid() )
				pc.Body.Velocity += knockback;
			else if ( hit.GameObject.Components.GetInAncestorsOrSelf<Rigidbody>() is { IsValid: true, MotionEnabled: true } rb )
				rb.Velocity += knockback;
		}

		BroadcastPunchEffects( origin + forward * 16f, isRight, hit.Hit, hit.EndPosition, hit.Normal );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void BroadcastPunchEffects( Vector3 swingPos, bool isRight, bool hit, Vector3 hitPos, Vector3 hitNormal )
	{
		if ( Application.IsDedicatedServer )
			return;

		// weap_fists.cog defines SwingFist01.wav / SwingFist04.wav.
		PlayOwnerSound( isRight ? "swingfist04.wav" : "swingfist01.wav", 1f, 200f, 1000f );

		if ( !hit )
			return;

		// +punch_exp -> exp_punch.snd (Punch03.wav) + +punchcloud (16-particle 00gsmoke.mat burst).
		PlayMountSound( "punch03.wav", hitPos );

		if ( Scene is not null )
		{
			var normal = hitNormal.LengthSquared > 1e-4f ? hitNormal.Normal : Vector3.Up;
			var fxGo = new GameObject( true, "SithPunchCloud" )
			{
				WorldPosition = hitPos + normal * 2.5f
			};
			var fx = fxGo.AddComponent<SithPunchCloudEffect>();
			fx.HitNormal = normal;
			fx.UnitScale = ContentMount?.UnitScale ?? 400f;
		}
	}
}

/// <summary>
/// Replicates JKDF2 +punchcloud (type=particle, material=00gsmoke.mat, count=16,
/// range=0.006 JKU, elementsize=0.004 JKU, maxthrust=4.0, timer=0.15s) on wall and flesh hits.
/// </summary>
[Hide]
[Library( "sith_punch_cloud_effect" )]
public sealed class SithPunchCloudEffect : Component
{
	[Property] public Vector3 HitNormal { get; set; } = Vector3.Up;
	[Property] public float UnitScale { get; set; } = 400f;

	private ParticleEffect _effect;
	private PointLight _light;
	private float _age;

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || Scene is null )
			return;

		var sprite = SithParticleAssets.GetOrCreateSquareSprite();
		if ( sprite is null )
			return;

		_effect = GameObject.AddComponent<ParticleEffect>();
		_effect.MaxParticles = 32;
		_effect.ApplyShape = false;
		_effect.ApplyColor = false;
		_effect.ApplyAlpha = false;
		_effect.ApplyRotation = false;
		_effect.Force = true;
		_effect.ForceDirection = new Vector3( 0f, 0f, -240f );
		_effect.Damping = 2.2f;

		var renderer = GameObject.AddComponent<ParticleSpriteRenderer>();
		renderer.Sprite = sprite;
		renderer.TextureFilter = Sandbox.Rendering.FilterMode.Point;
		renderer.Lighting = false;
		renderer.Shadows = false;
		renderer.Opaque = false;
		renderer.Additive = true;
		renderer.Scale = 1f;
		renderer.Alignment = ParticleSpriteRenderer.BillboardAlignment.LookAtCamera;

		float scale = UnitScale > 0f ? UnitScale : 400f;
		float dotSize = 0.004f * scale;
		var normal = HitNormal.LengthSquared > 1e-4f ? HitNormal.Normal : Vector3.Up;
		var palette = SithParticleAssets.PunchSparkColors;

		for ( int i = 0; i < 20; i++ )
		{
			var dir = Vector3.Random.Normal;
			if ( dir.Dot( normal ) < 0.05f )
				dir = (dir + normal * 1.1f).Normal;

			var p = _effect.Emit( WorldPosition + dir * Game.Random.Float( 0.5f, 2.5f ), 0f );
			p.Velocity = dir * Game.Random.Float( 70f, 170f ) + Vector3.Up * Game.Random.Float( 15f, 45f );
			p.Size = new Vector3( dotSize );
			p.Color = palette[Game.Random.Int( 0, palette.Length - 1 )];
			p.Alpha = 1f;
			p.DeathTime = p.BornTime + Game.Random.Float( 0.14f, 0.28f );
		}

		_light = GameObject.AddComponent<PointLight>();
		_light.Radius = 55f;
		_light.LightColor = new Color( 1f, 0.92f, 0.78f ) * 0.9f;
	}

	protected override void OnUpdate()
	{
		_age += Time.Delta;
		if ( _light.IsValid() )
		{
			float lt = Math.Clamp( 1f - _age / 0.08f, 0f, 1f );
			_light.LightColor = new Color( 1f, 0.92f, 0.78f ) * (0.9f * lt);
		}

		if ( _age >= 0.45f || (_age > 0.10f && (_effect is null || !_effect.IsValid() || _effect.Particles.Count == 0)) )
		{
			GameObject.Destroy();
		}
	}
}
