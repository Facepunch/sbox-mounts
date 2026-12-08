using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class FirearmWorld : BaseWeaponModel
{
	[Property] public SkinnedModelRenderer Cat { get; set; }
	[Property] public GameObject Flash { get; set; }
	[Property] public float DrawScale { get; set; }
	[Property] public Vector3 DrawScale3D { get; set; }
	int visibleTicks;

	public override void OnAttack( Vector3? hitPoint = null, Vector3? origin = null )
	{
		if ( Cat.IsValid() && Cat.GameObject.Enabled )
		{
			Cat.Animation.Parameters.TryTrigger( "b_attack" );
			return;
		}
		base.OnAttack( hitPoint, origin );
		if ( !Flash.IsValid() || visibleTicks != 0 ) return;
		Flash.LocalRotation = Rotation.FromRoll( Game.Random.Float( 0, 360 ) );
		Flash.LocalScale = (DrawScale3D + new Vector3( Jitter(), Jitter(), Jitter() )) * DrawScale;
		Flash.Enabled = true;
		visibleTicks = 4;
	}

	static float Jitter() => Game.Random.Float( -0.5f, 0.5f );

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( visibleTicks > 0 && --visibleTicks == 0 && Flash.IsValid() ) Flash.Enabled = false;
	}
}
