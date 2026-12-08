using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class Fists : BloodMeleeWeapon
{
	public record struct Punch( string Clip, float Duration, float Contact, float Variation, int Damage );

	[Property] public Punch[] Punches { get; set; }
	[Property] public SoundFile[] PunchSounds { get; set; }
	[Property] public float PlayerDamageScale { get; set; }
	[Property] public int HandSlot { get; set; }
	[Property] public Material[] HandSkins { get; set; }
	bool right;
	[Property] public GameObject LeftWorldPrefab { get; set; }
	GameObject leftWorld;

	protected override void CreateWorldModel()
	{
		base.CreateWorldModel();
		if ( !WorldModel.IsValid() || !LeftWorldPrefab.IsValid() ) return;
		var bone = Holder is Npcs.MountedPawn ? "MALE01 L Hand" : "hold_l";
		if ( HolderRenderer?.GetBoneObject( bone ) is not { } hand ) return;
		leftWorld = LeftWorldPrefab.Clone( new CloneConfig { Parent = hand, Transform = global::Transform.Zero } );
		leftWorld.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
	}

	protected override void DestroyWorldModel()
	{
		leftWorld?.Destroy();
		leftWorld = null;
		base.DestroyWorldModel();
	}

	protected override int BloodStages => System.Math.Max( BloodSkins.Length, HandSkins.Length );

	protected override bool AdvancesBloodStage( SceneTraceResult hit ) => IsFlesh( hit.Surface )
		&& (hit.GameObject.GetComponentInParent<BaseNpc>().IsValid() || hit.GameObject.GetComponentInParent<PlayerController>().IsValid());

	protected override void ApplyBloodStage( int stage )
	{
		if ( BloodSkins.Length > 0 ) base.ApplyBloodStage( System.Math.Min( stage, BloodSkins.Length ) );
		if ( HandSkins.Length > 0 ) ApplySkin( ViewModel, HandSlot, HandSkins[System.Math.Min( stage, HandSkins.Length ) - 1] );
	}

	public override void PrimaryAttack()
	{
		int index = (right ? 2 : 0) + Game.Random.Int( 0, 1 );
		right = !right;
		ThrowPunch( Punches[index] );
	}

	public override void SecondaryAttack() => ThrowPunch( Punches[4] );

	void ThrowPunch( Punch punch )
	{
		Damage = punch.Damage * (Owner.IsValid() ? PlayerDamageScale : 1);
		StartSwing( punch.Clip, punch.Duration, punch.Contact, Game.Random.Float( 0, punch.Variation ) );
	}

	protected override SoundFile GetBodySound( bool secondary ) => Game.Random.FromArray( PunchSounds );
}
