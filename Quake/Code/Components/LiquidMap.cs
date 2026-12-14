namespace Quake;

[Hide]
public sealed partial class LiquidMap : Component
{
	public readonly record struct Node( Vector3 Normal, float Distance, int Front, int Back );
	public sealed class TreeData : BlobData
	{
		public Node[] Nodes { get; set; } = [];
		public override void Serialize( ref Writer writer ) => writer.Stream.WriteArray( Nodes );
		public override void Deserialize( ref Reader reader ) => Nodes = reader.Stream.ReadArray<Node>();
	}

	[Property, Hide] public TreeData Tree { get; set; } = new();
	[Property] public int Root { get; set; } = -1;
	[Property] public BBox Bounds { get; set; }

	public enum Liquid { Dry = -1, Water = -3, Slime = -4, Lava = -5 }

	internal static float WaistHeight( float height ) => System.MathF.Min( 28, height * 0.5f );

	internal static bool IsWaistDeep( PlayerController player )
	{
		var feet = player.WorldPosition;
		if ( player.GetComponent<Mods.Copper.PlayerHealth>()?.Difficulty?.Liquids is { IsValid: true } map )
			return !(player.Body.IsValid() && player.Body.Tags.Has( "noclip" ))
				&& Mods.Copper.PlayerHealth.SampleWater( map, feet, player.CurrentHeight ).Depth >= 2;

		return ContainsLiquid( player, feet + Vector3.Up )
			&& ContainsLiquid( player, feet + Vector3.Up * WaistHeight( player.CurrentHeight ) );
	}

	internal static bool ContainsLiquid( PlayerController player, Vector3 point )
	{
		foreach ( var map in player.Scene.GetAll<LiquidMap>() )
			if ( map.Active && map.Sample( point ) != LiquidMap.Liquid.Dry ) return true;
		if ( !player.Body.IsValid() ) return false;
		foreach ( var collider in player.Body.Touching )
		{
			if ( !collider.IsValid() || !collider.Tags.Has( "water" ) ) continue;
			if ( collider.GetComponentInParent<WaterBody>() is { } water ? water.Contains( point )
				: collider.FindClosestPoint( point ).DistanceSquared( point ) < 0.01f ) return true;
		}
		return false;
	}

	public Liquid Sample( Vector3 worldPosition )
	{
		var point = WorldTransform.PointToLocal( worldPosition );
		if ( !Bounds.Contains( point ) ) return Liquid.Dry;
		return SampleLocal( Tree.Nodes, Root, point );
	}

	internal static Liquid SampleLocal( Node[] nodes, int index, Vector3 point )
	{
		while ( index >= 0 )
		{
			if ( index >= nodes.Length ) return Liquid.Dry;
			ref readonly var node = ref nodes[index];
			int next = Vector3.Dot( point, node.Normal ) >= node.Distance ? node.Front : node.Back;
			if ( next >= index ) return Liquid.Dry;
			index = next;
		}
		return (Liquid)index;
	}
}
