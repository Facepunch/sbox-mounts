using System;

namespace Quake;

public abstract class LightningWeapon : Weapon
{
	[Property] public Model Bolt { get; set; }
	private TimeUntil beamUntil;
	private readonly LightningBeam visual = new();

	protected virtual void OnPulse( Vector3 start, bool first ) { }

	protected void Strike( Vector3 start, Vector3 traceEnd, Vector3 origin, Vector3 extension, float damage )
	{
		var end = Scene.Trace.Ray( start, traceEnd ).IgnoreGameObjectHierarchy( Attacker )
			.WithoutTags( "trigger", "player", "npc", "playerclip" ).Run().EndPosition;
		ShowBeam( start, end );
		var delta = end + extension - origin;
		var ray = new Ray( origin, delta.Normal );
		float reach = delta.Length;
		var middle = Hit( ray, reach, damage );
		// The retail progs assign the negated Y component to both horizontal offsets.
		var side = new Vector3( 1, 1, 0 ) * (-ray.Forward.y * 16);
		if ( side.LengthSquared < 0.000001f ) return;
		var left = Hit( new Ray( origin + side, ray.Forward ), reach, damage, middle );
		Hit( new Ray( origin - side, ray.Forward ), reach, damage, middle, left );
	}

	private IDamageable Hit( Ray ray, float reach, float damage, IDamageable skip = null, IDamageable other = null )
	{
		var hit = BulletTrace( ray, reach, 0 ).Run();
		var target = hit.GameObject?.GetComponentInParent<IDamageable>();
		if ( target is Component actor && actor.GetComponent<Mods.Hipnotic.Wetsuit>() is not { Effective: true } && target != skip && target != other )
			ShootBullet( hit, damage, 0, Attacker, GameObject, ["shock"], hitboxTags: false );
		return target;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ShowBeam( Vector3 start, Vector3 end )
	{
		OnPulse( start, beamUntil <= 0 );
		if ( Application.IsHeadless ) return;
		beamUntil = 0.2f;
		visual.Show( Scene.SceneWorld, Bolt, start, end );
	}

	protected override void OnDisabled()
	{
		visual.Clear();
		base.OnDisabled();
	}
}
