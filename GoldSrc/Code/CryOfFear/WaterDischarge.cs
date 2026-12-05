using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

[Hide]
public sealed class WaterDischarge : MapEntity
{
	const float Radius = 1024;
	const int ShockDamage = 1 << 8;

	[Property] public float Damage { get; set; }
	[Property, Hide] public Vector4[][] LiquidCells { get; set; } = [];

	public override void TurnOn( GameObject activator = null ) => Trigger( activator );
	public override void TurnOff( GameObject activator = null ) => Trigger( activator );

	public override void Trigger( GameObject activator = null )
	{
		if ( !Networking.IsHost || !CanTrigger ) return;
		var actors = Scene.GetAllComponents<SewerBoss>().Select( boss => boss.GameObject )
			.Concat( Scene.GetAllComponents<PlayerController>().Select( player => player.GameObject ) ).Distinct().ToArray();
		foreach ( var actor in actors )
		{
			if ( !actor.IsValid() || actor.WorldPosition.DistanceSquared( WorldPosition ) > Radius * Radius ||
				actor.GetComponent<IDamageable>() is not { Health: > 0 } target ) continue;

			// GoldSrc gives a walking actor a water level as soon as its feet enter the liquid.
			var feet = actor.WorldPosition + Vector3.Up;
			if ( !InLiquid( feet ) ) continue;
			target.OnDamage( new EntityDamage( Damage, ShockDamage, GameObject, feet ) );
		}
	}

	bool InLiquid( Vector3 point )
	{
		if ( WaterBody.Find( Scene, point ).IsValid() ) return true;
		point = Map.IsValid() ? Map.WorldTransform.PointToLocal( point ) : point;
		return LiquidCells.Any( cell => cell.All( plane =>
			Vector3.Dot( point, new Vector3( plane.x, plane.y, plane.z ) ) >= plane.w ) );
	}
}
