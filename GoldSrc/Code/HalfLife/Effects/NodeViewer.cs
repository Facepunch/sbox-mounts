using System.IO;
using GoldSrc.Bsp;
using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class NodeViewer : MapEntity
{
	[Property] public int Hull { get; set; } = 1;
	List<Vector3> _points;
	int _draw;

	internal static NodeViewer Create( Entity entity )
	{
		var viewer = MapBuilder.CreatePoint( entity ).AddComponent<NodeViewer>();
		viewer.Hull = entity.ClassName switch { "node_viewer_fly" => 3, "node_viewer_large" => 2, _ => 1 };
		return viewer;
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( _points is null )
		{
			if ( !Map.IsValid() || Map.GetComponentInParent<MapInstance>() is not { IsLoaded: true } instance ) return;
			var name = Path.GetFileNameWithoutExtension( Path.GetFileNameWithoutExtension( Map.CampaignMapPath ) );
			if ( Sandbox.Mounting.Directory.Get( "hl1" ) is not HalfLifeMount mount ||
				mount.FindFile( $"maps/graphs/{name}.nod" ) is not {} path || Hull is < 1 or > 3 )
			{
				GameObject.Destroy();
				return;
			}
			try
			{
				var graph = new NodeGraph( mount.ReadContent( path ) );
				_points = graph.Routes( Hull, Map.WorldTransform.PointToLocal( WorldPosition ), peek =>
					!Scene.Trace.Ray( WorldPosition, Map.WorldTransform.PointToWorld( peek ) ).WithoutTags( "npc", "player", "playercontroller", "trigger" ).Run().Hit );
			}
			catch ( System.Exception ex ) when ( ex is IOException or InvalidDataException )
			{
				Log.Warning( $"{path}: {ex.Message}" );
				GameObject.Destroy();
				return;
			}
		}
		Color color = Hull switch { 3 => new Color32( 160, 100, 255 ), 2 => new Color32( 100, 255, 160 ), _ => new Color32( 255, 160, 100 ) };
		var count = System.Math.Min( 20, _points.Count - _draw );
		if ( count > 0 )
		{
			var points = new Vector3[count];
			for ( int i = 0; i < count; i++ ) points[i] = Map.WorldTransform.PointToWorld( _points[_draw++] );
			Draw( points, color.WithAlpha( 128f / 255 ) );
		}
		if ( _draw >= _points.Count ) GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Draw( Vector3[] points, Color color )
	{
		if ( Application.IsDedicatedServer ) return;
		for ( int i = 0; i < points.Length; i += 2 )
			EnergyBeam.Show( points[i], points[i + 1], color, "laserbeam", "Node route", 4, 25 );
	}
}
