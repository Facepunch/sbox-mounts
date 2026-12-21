using Sandbox;
using Sandbox.Animation;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record ChainsawSetup( string Mesh, string Ammo, int Reserve, float Draw, float Prep, float Cut, float End, float Alternate,
	float Rate, float Interval, float Damage, float Reach, float NpcReach, string StartSound, string IdleSound, string LoopSound, string EndSound, string SwingSound,
	BloodSkinSetup Blood, string[] ChainSkins, string WallSound, string[] BodySounds, string Smoke, string Dirt, string Sparks ) : WeaponSetup
{
	internal static readonly StreamClips Saw = new( "Shoot1Prep", "Shoot1", "Shoot1End", ["Shoot1Left", "Shoot1Right"] );
	internal static readonly StreamClips Trimmer = new( "Shoot1_In", "Shoot1_Loop", "Shoot1_Out", ["Shoot2"] );
	public string SeverTag { get; init; }
	public string BodyTag { get; init; }
	public float SpinUp { get; init; }
	public float SpinDown { get; init; }
	public float CutSpeedVariation { get; init; }
	public string WeedMesh { get; init; }
	public string WeedEffect { get; init; }
	public string WeedSound { get; init; }
	public StreamClips Animations => SpinUp > 0 ? Trimmer : Saw;

	public override Weapon Create( GameObject root, string mount )
	{
		Chainsaw weapon;
		if ( SpinUp > 0 )
		{
			var trimmer = root.AddComponent<WeedWhacker>();
			trimmer.SpinUp = SpinUp;
			trimmer.SpinDown = SpinDown;
			trimmer.Plant = Model.Load( $"mount://{mount}/models/{WeedMesh}.vmdl" );
			trimmer.Shreds = Effect( WeedEffect );
			trimmer.ShredSound = Sample( WeedSound );
			weapon = trimmer;
		}
		else weapon = root.AddComponent<Chainsaw>();
		Blood.Apply( weapon, mount );
		weapon.ChainSkins = ChainSkins?.Select( path => Material.Load( $"mount://{mount}/{path}" ) ).ToArray();
		GameObject Effect( string path ) => GameObject.GetPrefab( $"mount://{mount}/{path}" );
		SoundFile Sample( string path ) => SoundFile.Load( $"mount://{mount}/sounds/{path}.vsnd" );
		weapon.WallImpact = new( Effect( Smoke ), Effect( Dirt ), Effect( Sparks ), true, SpinUp > 0 ? 0.15f : 0.65f );
		weapon.ImpactSoundPath = $"mount://{mount}/sounds/{WallSound}.vsnd";
		weapon.BodySounds = BodySounds.Select( Sample ).ToArray();
		Clip ClipFor( string name ) => Clip.Load( $"mount://{mount}/{Mesh}/{name}.anim" );
		SoundEvent SoundFor( string path ) => GameResource.Load<SoundEvent>( $"mount://{mount}/{path}" );
		weapon.PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( $"mount://{mount}/{Ammo}" );
		weapon.UsesClips = false;
		weapon.StartingAmmo = Reserve;
		weapon.DeployTime = ClipFor( "Load" ).Duration / Draw;
		weapon.StartDuration = Weapon.FireTweenDuration + ClipFor( Animations.Start ).Duration / Prep;
		weapon.CutDuration = ClipFor( Animations.Cut ).Duration / Cut;
		weapon.SpeedVariation = CutSpeedVariation / Cut;
		weapon.EndDuration = Weapon.FireTweenDuration + ClipFor( Animations.End ).Duration / End;
		weapon.SecondarySwings = Animations.Swings.Select( name =>
		{
			var clip = ClipFor( name );
			var contact = Base.AnimationNotify.TimeOf( clip, "Notify_AltFireHit" ) / Alternate;
			return new MeleeWeapon.SwingAnimation( name, Weapon.FireTweenDuration + clip.Duration / Alternate, Weapon.FireTweenDuration + contact, 0 );
		} ).ToArray();
		weapon.SeverTag = SeverTag;
		weapon.BodyTag = BodyTag;
		weapon.FuelRate = Rate;
		weapon.HitInterval = Interval;
		weapon.Damage = Damage;
		weapon.PlayerRange = 2 * Reach * Units.InchesPerUnit;
		weapon.NpcRange = 2 * NpcReach * Units.InchesPerUnit;
		weapon.StartSound = SoundFor( StartSound );
		weapon.EndSound = SoundFor( EndSound );
		weapon.AlternateSwingSound = SoundFor( SwingSound );
		weapon.IdleMotor = Loop( IdleSound );
		weapon.Motor = Loop( LoopSound );
		return weapon;

		SoundPointComponent Loop( string path )
		{
			var point = root.AddComponent<SoundPointComponent>();
			point.Enabled = false;
			point.SoundEvent = SoundFor( path );
			return point;
		}
	}
}
