using Sandbox.Animation;

namespace Source1.L4d2;

[WeaponHoldPose( "minigun" )]
public sealed class MinigunOperatorPose : WeaponHoldPoseBuilder<Valve.Left4Dead2>
{
	protected override Graph Build( string name ) => L4d.MinigunOperatorPose.Build( Host, "survivor_coach" );
}
