using Sandbox.Animation;

namespace Quake.Mods.Hipnotic;

internal sealed class GremlinPopulation( Scene scene ) : GameObjectSystem<GremlinPopulation>( scene )
{
	internal int Originals, Offspring;
}

public sealed partial class Gremlin
{
	[Property] public Graph Feed { get; set; }
	[Property] public Graph Birth { get; set; }
	[Property] public string BiteSound { get; set; }
	private MonsterCorpse meal;
	private TimeUntil search;
	private int nextBite;
	private bool offspring;

	protected override void OnStart()
	{
		base.OnStart();
		if ( Networking.IsHost && !offspring ) Scene.GetSystem<GremlinPopulation>().Originals++;
	}

	private void FindMeal()
	{
		search = 1;
		float range = Game.Random.Float( 700 );
		meal = null;
		foreach ( var body in Scene.GetAllComponents<MonsterCorpse>() )
		{
			var delta = body.WorldPosition - (WorldPosition + Vector3.Up * 24);
			if ( body.GameObject.IsDestroyed || System.MathF.Abs( delta.z ) >= 80 || delta.Length >= range ) continue;
			if ( Scene.Trace.Ray( EyePosition, body.WorldPosition ).IgnoreGameObjectHierarchy( GameObject )
				.IgnoreGameObjectHierarchy( body.GameObject ).WithoutTags( "trigger", "player", "npc" ).Run().Hit ) continue;
			meal = body;
			range = delta.Length;
		}
		if ( !meal.IsValid() ) return;
		if ( !CanReachMeal() )
		{
			Movement?.MoveTo( meal.WorldPosition - Vector3.Up * 24, 48, Movement.RunSpeed );
			return;
		}
		Movement?.Stop();
		WorldRotation = Rotation.FromYaw( (meal.WorldPosition - WorldPosition).EulerAngles.yaw );
		nextBite = 5;
		Begin( Activity.Feed );
	}

	private bool CanReachMeal() => (WorldPosition + Vector3.Up * 24).DistanceSquared( meal.WorldPosition ) <= 64 * 64;

	private void TrySplit()
	{
		var population = Scene.GetSystem<GremlinPopulation>();
		if ( population.Offspring >= 2 * population.Originals || GetComponent<BoxCollider>() is not { } hull ) return;
		var bounds = hull.GetWorldBounds().Translate( -WorldPosition ).Grow( -1 );
		for ( int i = 0; i < 10; i++ )
		{
			var pos = WorldPosition + Rotation.FromYaw( WorldRotation.Yaw() + i * 36 ).Forward * 80;
			if ( Scene.Trace.Box( bounds, WorldPosition, pos ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run().Hit ) continue;
			if ( GameObject.GetPrefab( GameObject.PrefabInstanceSource ) is not { IsValid: true } prefab ) return;
			var child = prefab.Clone( new Transform( pos, WorldRotation ) ).GetComponent<Gremlin>();
			child.offspring = true;
			child.Level = Level;
			child.Health = Health = System.Math.Max( Health, 100 ) * 0.5f;
			child.Begin( Activity.Birth );
			population.Offspring++;
			if ( Level.IsValid() ) Level.TotalMonsters++;
			if ( Networking.IsActive ) child.GameObject.NetworkSpawn();
			return;
		}
	}
}
