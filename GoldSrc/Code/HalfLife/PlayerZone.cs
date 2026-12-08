using GoldSrc.Bsp;
using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class PlayerZone : MapEntity
{
	[Property] public ClipPlane[] Standing { get; set; } = [];
	[Property] public ClipPlane[] Crouched { get; set; } = [];
	[Property] public string InTarget { get; set; }
	[Property] public string OutTarget { get; set; }
	[Property] public string InCount { get; set; }
	[Property] public string OutCount { get; set; }

	internal static PlayerZone Create( Entity entity, BspFile bsp )
	{
		var zone = MapBuilder.CreatePoint( entity ).AddComponent<PlayerZone>();
		var model = bsp.Models[entity.BrushModelIndex];
		zone.Standing = bsp.GetHullPlanes( model.HeadNode1 );
		zone.Crouched = bsp.GetHullPlanes( model.HeadNode3 );
		zone.InTarget = entity.GetString( "intarget" );
		zone.OutTarget = entity.GetString( "outtarget" );
		zone.InCount = entity.GetString( "incount" );
		zone.OutCount = entity.GetString( "outcount" );
		return zone;
	}

	public override void Trigger( GameObject activator = null ) => Count( activator, UseType.Toggle, 0 );
	public override void TurnOn( GameObject activator = null ) => Count( activator, UseType.On, 0 );
	public override void TurnOff( GameObject activator = null ) => Count( activator, UseType.Off, 0 );
	public override void SetValue( float value, GameObject activator = null ) => Count( activator, UseType.Set, value );

	void Count( GameObject activator, UseType use, float value )
	{
		if ( !Networking.IsHost || !CanTrigger || !Map.IsValid() || !IsMasterTriggered( activator ) ) return;
		int inside = 0, outside = 0;
		var inOutput = Map.BuildOutput( InTarget, use );
		var outOutput = Map.BuildOutput( OutTarget, use );
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			var center = player.WorldPosition + Vector3.Up * (player.IsDucking ? 18 : 36);
			var hit = ClipPlane.IsSolid( player.IsDucking ? Crouched : Standing, WorldTransform.PointToLocal( center ) );
			if ( hit ) inside++; else outside++;
			Fire( hit ? inOutput : outOutput, player.GameObject, value );
		}
		Fire( Map.BuildOutput( InCount, UseType.Set ), activator, inside );
		Fire( Map.BuildOutput( OutCount, UseType.Set ), activator, outside );
	}
}
