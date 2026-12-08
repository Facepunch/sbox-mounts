using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public abstract class Cycler : MapEntity, Component.IPressable
{
	public override void TurnOff( GameObject activator = null ) => Trigger( activator );

	bool IPressable.Press( IPressable.Event e )
	{
		if ( !e.Source.IsValid() ) return false;
		Press( e.Source.GameObject );
		return true;
	}

	[Rpc.Host]
	void Press( GameObject source )
	{
		var player = source?.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() || player.WorldPosition.Distance( WorldPosition ) > 160 ||
			(Rpc.Caller is not null && player.Network.Owner != Rpc.Caller) ) return;
		Trigger( player.GameObject );
	}
}
