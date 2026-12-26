using Sandbox;

namespace BlakeStone;

public abstract class BlakeUse : Component, Component.IPressable
{
	[Property] public BlakeWorld World { get; set; }
	protected abstract void Operate( PlayerController player );

	bool IPressable.Press( IPressable.Event e )
	{
		var player = e.Source.IsValid() ? e.Source.GameObject.GetComponentInParent<PlayerController>() : null;
		if ( !player.IsValid() || !World.IsValid() ) return false;
		if ( Networking.IsHost ) Operate( player );
		else RequestUse( player.GameObject );
		return true;
	}

	[Rpc.Host]
	void RequestUse( GameObject user )
	{
		if ( !World.IsValid() || !user.IsValid() || user.Network.Owner != Rpc.Caller ) return;
		var player = user.GetComponent<PlayerController>();
		var box = GetComponent<BoxCollider>( true );
		if ( !player.IsValid() || !box.IsValid() || !box.Enabled ) return;
		var point = box.FindClosestPoint( player.EyePosition );
		if ( point.Distance( player.EyePosition ) > player.ReachLength ) return;
		var hit = Scene.Trace.Ray( player.EyePosition, point ).IgnoreGameObjectHierarchy( user ).WithoutTags( "trigger" ).Run();
		if ( hit.Hit && hit.GameObject != GameObject ) return;
		Operate( player );
	}
}

public sealed class Concession : BlakeUse
{
	[Property] public bool Food { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public int Stock { get; set; }

	protected override void Operate( PlayerController player )
	{
		var owner = player.Network.Owner ?? Connection.Local;
		if ( owner == null || player.GetComponentInParent<IDamageable>() is not { Health: > 0 } vitals ) return;
		int health = (int)vitals.Health, left = Stock;
		var result = World.Inventory( owner ).Purchase( Food, ref left, ref health );
		if ( left != Stock )
		{
			Stock = left;
			vitals.Health = health;
		}
		World.PlayCue( 64 + result.Sound, player.WorldPosition );
		World.Display( player, result.Text );
	}
}
