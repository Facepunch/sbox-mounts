using Sandbox;
using Sandbox.Animation;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record MeleeSetup( string Mesh, AttackAnimations Attacks, float DrawSpeed, float PlayerReach, float NpcReach, float Damage, bool Shovel, bool TwoHanded,
	string ImpactSound, string BodySound, string StabSound )
 : WeaponSetup
{
	public (string Smoke, string Dirt, string Sparks, bool SoundAtContact, bool StaticOnly, bool StaticDirt)? WallImpact { get; init; }
	public MeleeWeapon.SwingAlert PrimaryAlert { get; init; }
	public MeleeWeapon.SwingAlert SecondaryAlert { get; init; }
	public string PrimaryDamageTag { get; init; }
	public string AlternateDamageTag { get; init; }
	public bool IsBaton { get; init; }
	public string PawnFiringMode { get; init; }
	public float TraceAccuracy { get; init; }
	public Vector3 ThrowOffset { get; init; }
	public bool Machete { get; init; }
	public string BladeProjectile { get; init; }
	public string CatchSound { get; init; }
	public bool AimDirectedSwings { get; init; }
	public (float Slash, float Backstab, string Sound)? Knife { get; init; }
	public float PrepVariation { get; init; }
	public MeleeThrowSetup Throw { get; init; }
	public float? SwingPrepSpeed { get; init; }
	public float? ChargedDamage { get; init; }
	public BloodSkinSetup Blood { get; init; }
	public float? KickMomentum { get; init; }
	public float? MultiplayerDamage { get; init; }
	public string SwingSound { get; init; }
	public string AlternateSwingSound { get; init; }
	public float KickFov { get; init; }
	public float MissedKickRange { get; init; }
	public FistSetup Fists { get; init; }
	public override MeleeWeapon Create( GameObject root, string mount )
	{
		MeleeWeapon weapon;
		if ( KickMomentum is float momentum )
		{
			var kick = root.AddComponent<Kick>();
			kick.Momentum = momentum * Units.InchesPerUnit;
			kick.DisplayFov = KickFov;
			kick.MissRange = MissedKickRange;
			weapon = kick;
		}
		else if ( Blood is not null )
		{
			BloodMeleeWeapon bloody;
			if ( SwingPrepSpeed is float prepSpeed )
			{
				WindupMeleeWeapon windup = Throw.Scythe ? root.AddComponent<Scythe>() : root.AddComponent<Sledge>();
				Throw.Apply( windup, mount, Mesh, PrepVariation );
				windup.PrepVariation = PrepVariation / prepSpeed;
				string prep = windup is Scythe ? "PullBackSwing" : "PrepSwing";
				windup.PrepTime = Clip.Load( $"mount://{mount}/models/{Mesh}.vmdl/{prep}.anim" ).Duration / prepSpeed;
				bloody = windup;
			}
			else if ( Knife is { } attacks )
			{
				var knife = root.AddComponent<Bali>();
				knife.AlternateDamage = attacks.Slash;
				knife.BackstabDamage = attacks.Backstab;
				knife.BackstabSoundPath = SamplePath( attacks.Sound );
				bloody = knife;
			}
			else if ( ChargedDamage is float charged )
			{
				var axe = root.AddComponent<Axe>();
				var clip = Clip.Load( $"mount://{mount}/models/{Mesh}.vmdl/Shoot1Right.anim" );
				float start = clip.Duration * Attacks.ReleaseFrame;
				axe.ChargedDamage = charged;
				axe.WindupSpeed = Attacks.ChargeSpeed;
				axe.WaitTime = Base.AnimationNotify.TimeOf( clip, "Notify_WaitToSwing" );
				axe.SecondaryDelay = (clip.Duration - start) / Attacks.AlternateSpeed;
				axe.SecondaryContact = (Base.AnimationNotify.TimeOf( clip, "Notify_StartHit" ) - start) / Attacks.AlternateSpeed;
				axe.ReleaseVariation = Attacks.RightPunchVariation.Value;
				bloody = axe;
			}
			else if ( Machete )
			{
				var blade = root.AddComponent<Machete>();
				if ( BladeProjectile is not null )
				{
					blade.Projectile = GameObject.GetPrefab( $"mount://{mount}/{BladeProjectile}" );
					blade.CatchSoundPath = SamplePath( CatchSound );
					var clip = Clip.Load( $"mount://{mount}/models/{Mesh}.vmdl/Shoot2.anim" );
					blade.SecondaryContact = Base.AnimationNotify.TimeOf( clip, "NotifyMacheteThrow" ) / Attacks.AlternateSpeed;
					blade.SecondaryDelay = clip.Duration / Attacks.AlternateSpeed;
				}
				blade.AimDirectedSwings = AimDirectedSwings;
				bloody = blade;
			}
			else bloody = root.AddComponent<BloodMeleeWeapon>();
			Blood.Apply( bloody, mount );
			weapon = bloody;
		}
		else weapon = Fists?.Create( root, mount, Mesh, Attacks ) ?? root.AddComponent<MeleeWeapon>();
		weapon.DeployTime = Clip.Load( $"mount://{mount}/models/{Mesh}.vmdl/Load.anim" ).Duration / DrawSpeed;
		if ( Fists is null && Attacks.Swings is { } swings )
		{
			weapon.PrimarySwings = swings.Where( s => !s.Secondary ).Select( Swing ).ToArray();
			weapon.SecondarySwings = swings.Where( s => s.Secondary ).Select( Swing ).ToArray();
		}
		else if ( Fists is null )
		{
			var primary = Clip.Load( $"mount://{mount}/models/{Mesh}.vmdl/Shoot1.anim" );
			weapon.PrimaryDelay = primary.Duration / Attacks.ShootSpeed;
			weapon.PrimaryContact = Base.AnimationNotify.TimeOf( primary, weapon switch { Kick => "NotifyKickHit", Sledge => "NotifySledgeSmash", Scythe => "NotifyScytheChop", _ => "Notify_StartHit" } ) / Attacks.ShootSpeed;
			if ( Attacks.AlternateSpeed > 0 )
			{
				var secondary = Clip.Load( $"mount://{mount}/models/{Mesh}.vmdl/Shoot2.anim" );
				weapon.SecondaryDelay = secondary.Duration / Attacks.AlternateSpeed;
				weapon.SecondaryContact = Base.AnimationNotify.TimeOf( secondary, "Notify_StartHit" ) / Attacks.AlternateSpeed;
			}
		}
		weapon.SpeedVariation = Attacks.ShootSpeedVariation / Attacks.ShootSpeed;
		// The direct trace spans the diameter of the original melee search sphere.
		weapon.PlayerRange = PlayerReach * 2 * Units.InchesPerUnit;
		weapon.PrimaryAlert = PrimaryAlert;
		weapon.SecondaryAlert = SecondaryAlert;
		weapon.IsBaton = IsBaton;
		weapon.PawnFiringMode = PawnFiringMode;
		weapon.NpcRange = NpcReach * 2 * Units.InchesPerUnit;
		weapon.Npc = weapon.Npc with { MaxRange = weapon.NpcRange };
		weapon.TraceDeviation = 500 * TraceAccuracy * Units.InchesPerUnit;
		weapon.Damage = Damage;
		weapon.MultiplayerDamage = MultiplayerDamage;
		weapon.PrimaryDamageTag = PrimaryDamageTag;
		weapon.AlternateDamageTag = AlternateDamageTag;
		weapon.CuttingAlternate = Shovel;
		weapon.HoldType = Fists is not null ? WeaponHolds.Fists : TwoHanded ? WeaponHolds.MeleeTwoHanded : WeaponHolds.Melee;
		weapon.UsesAmmo = false;
		if ( SwingSound is not null ) weapon.AttackSound = GameResource.Load<SoundEvent>( $"mount://{mount}/{SwingSound}" );
		if ( AlternateSwingSound is not null ) weapon.AlternateSwingSound = GameResource.Load<SoundEvent>( $"mount://{mount}/{AlternateSwingSound}" );
		if ( WallImpact is { } fx ) weapon.WallImpact = new( Effect( fx.Smoke ), Effect( fx.Dirt ), Effect( fx.Sparks ), fx.SoundAtContact, StaticOnly: fx.StaticOnly, StaticDirt: fx.StaticDirt );
		weapon.ImpactSoundPath = SamplePath( ImpactSound );
		weapon.BodySoundPath = SamplePath( BodySound ) ?? weapon.ImpactSoundPath;
		weapon.AlternateBodySoundPath = SamplePath( StabSound ) ?? weapon.BodySoundPath;
		weapon.ThrowOffset = ThrowOffset.WithY( -ThrowOffset.y ) * Units.InchesPerUnit;
		return weapon;

		GameObject Effect( string path ) => path is null ? null : GameObject.GetPrefab( $"mount://{mount}/{path}" );
		string SamplePath( string path ) => string.IsNullOrEmpty( path ) ? null : $"mount://{mount}/sounds/{path}.vsnd";
		MeleeWeapon.SwingAnimation Swing( SwingClip swing )
		{
			var clip = Clip.Load( $"mount://{mount}/models/{Mesh}.vmdl/{swing.Name}.anim" );
			float speed = swing.Secondary ? Attacks.AlternateSpeed : Attacks.ShootSpeed;
			float variation = Machete && swing.Secondary ? 0 : Attacks.ShootSpeedVariation / speed;
			return new( swing.Trigger, clip.Duration / speed, Base.AnimationNotify.TimeOf( clip, Machete ? "NotifyMacheteChop" : "Notify_StartHit" ) / speed, variation );
		}
	}
}
