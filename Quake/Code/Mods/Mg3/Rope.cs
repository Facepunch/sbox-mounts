namespace Quake.Mods.Mg3;

[Hide]
public sealed class Rope : Component, Component.DontExecuteOnServer
{
	[Property] public Model Model { get; set; }
	private readonly List<SkinnedModelRenderer> pieces = [];
	private int lastSegments = -1;
	private Vector3 lastBase;

	protected override void OnFixedUpdate()
	{
		if ( Model is not { IsError: false } ) return;
		var origin = WorldPosition;
		var reach = WorldRotation.Up * 2048 * WorldScale.z;
		var trace = Scene.Trace.WithTag( "world" );
		var bottom = trace.Ray( origin, origin - reach ).Run().EndPosition;
		var top = trace.Ray( origin, origin + reach ).Run().EndPosition;
		var start = WorldTransform.PointToLocal( bottom );
		int segments = System.Math.Clamp( (int)((WorldTransform.PointToLocal( top ).z - start.z) / 32), 0, 128 );
		if ( segments == lastSegments && start.AlmostEqual( lastBase, 0.001f ) ) return;
		int count = segments / 4 + 1;
		while ( pieces.Count > count )
		{
			pieces[^1].GameObject.Destroy();
			pieces.RemoveAt( pieces.Count - 1 );
		}
		for ( int i = 0; i < count; i++ )
		{
			int frame = i == count - 1 ? segments % 4 : 3;
			if ( i == pieces.Count )
			{
				var go = new GameObject( GameObject, true, "Rope segment" ) { NetworkMode = NetworkMode.Never };
				var renderer = go.AddComponent<SkinnedModelRenderer>();
				renderer.Model = Model;
				renderer.UseAnimGraph = false;
				pieces.Add( renderer );
			}
			var piece = pieces[i];
			piece.LocalPosition = start + Vector3.Up * (128 * i);
			if ( segments == lastSegments ) continue;
			for ( int pose = 1; pose <= 3; pose++ )
				piece.Morphs.Set( AliasModel.Channel( pose ), pose == frame ? 1 : 0, 0 );
		}
		lastSegments = segments;
		lastBase = start;
	}
}
