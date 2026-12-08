using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

internal static class ProjectileAlert
{
	internal static GameObject Attach( GameObject projectile, GameObject thrower, Vector2 size )
	{
		if ( size.x <= 0 || size.y <= 0 ) return null;

		var alert = new GameObject( projectile, false, "Projectile alert" ) { NetworkMode = NetworkMode.Never };
		alert.Tags.Add( "trigger" );
		alert.WorldRotation = Rotation.Identity;
		var trigger = alert.AddComponent<HullCollider>();
		trigger.IsTrigger = true;
		trigger.Type = HullCollider.PrimitiveType.Cylinder;
		trigger.Radius = size.x;
		trigger.Height = 2 * size.y;
		trigger.OnObjectTriggerEnter = other => other.GetComponentInParent<Npcs.MountedPawn>()?.NoticeSwing( thrower, projectile.WorldPosition, projectile );
		alert.Enabled = true;
		return alert;
	}
}
