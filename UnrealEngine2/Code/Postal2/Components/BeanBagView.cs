using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class BeanBagView : FirearmView
{
	GameObject barrel;
	Rotation rest;
	float angle, target;

	public override void OnAttack( Vector3? hitPoint = null, Vector3? origin = null )
	{
		base.OnAttack( hitPoint, origin );
		if ( !barrel.IsValid() )
		{
			barrel = Renderer.GetBoneObject( "Bone_Barrel" );
			if ( !barrel.IsValid() ) return;
			rest = barrel.LocalRotation;
			barrel.Flags |= GameObjectFlags.ProceduralBone;
		}

		target += 90;
		if ( target < 360 ) return;
		target -= 360;
		angle -= 360;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( angle == target || !barrel.IsValid() ) return;
		angle = angle.Approach( target, 90 * 2.95f * Time.Delta );
		barrel.LocalRotation = rest * Rotation.FromRoll( angle );
	}
}
