using Sandbox;
using Sandbox.Animation;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record FistSetup( BloodSkinSetup Blood, int HandSlot, string[] HandSkins, int Jab, int Uppercut, int Downward, float PlayerScale, string[] Sounds )
{
	internal string LeftWorld { get; set; }
	internal static readonly SwingClip[] Swings = [new( "left_jab" ), new( "left_uppercut" ), new( "right_jab", true ), new( "right_uppercut", true ), new( "left_downwards" )];

	public Fists Create( GameObject root, string mount, string mesh, AttackAnimations attacks )
	{
		var weapon = root.AddComponent<Fists>();
		if ( LeftWorld is not null ) weapon.LeftWorldPrefab = GameObject.GetPrefab( $"mount://{mount}/{LeftWorld}" );
		Blood.Apply( weapon, mount );
		weapon.HandSlot = HandSlot;
		weapon.HandSkins = HandSkins.Select( path => Material.Load( $"mount://{mount}/{path}" ) ).ToArray();
		weapon.PlayerDamageScale = PlayerScale;
		weapon.PunchSounds = Sounds.Select( s => SoundFile.Load( $"mount://{mount}/sounds/{s}.vsnd" ) ).ToArray();
		weapon.Punches = Swings.Select( swing =>
		{
			var name = swing.Name;
			var clip = Clip.Load( $"mount://{mount}/models/{mesh}.vmdl/{name}.anim" );
			bool right = swing.Secondary;
			float speed = right ? attacks.AlternateSpeed : attacks.ShootSpeed;
			int damage = name.EndsWith( "jab" ) ? Jab : name.EndsWith( "uppercut" ) ? Uppercut : Downward;
			return new Fists.Punch( swing.Trigger, clip.Duration / speed, Base.AnimationNotify.TimeOf( clip, "Notify_StartHit" ) / speed,
				right ? attacks.RightPunchVariation.Value : attacks.ShootSpeedVariation / speed, damage );
		} ).ToArray();
		return weapon;
	}
}
