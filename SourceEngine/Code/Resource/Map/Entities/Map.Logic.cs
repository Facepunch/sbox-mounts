namespace Source1;

partial class MapLoader
{
	private abstract class LogicLoader<T> : EntityLoader where T : Component, new()
	{
		public override bool SupportsSkybox => false;

		public override void Load( EntityBuilder builder, MapEntity entity )
		{
			var point = new GameObject( builder.World, true, entity.Get( "targetname", entity.Get( "classname" ) ) );
			point.LocalPosition = entity.Vector( "origin" );
			var logic = point.AddComponent<T>();
			Configure( logic, entity );
			builder.RegisterEntityIO( entity, logic );
		}

		protected abstract void Configure( T logic, MapEntity entity );
	}

	private sealed class CounterLoader : LogicLoader<MapCounter>
	{
		protected override void Configure( MapCounter counter, MapEntity entity )
		{
			counter.Value = entity.Number( "startvalue" );
			counter.Minimum = entity.Number( "min" );
			counter.Maximum = entity.Number( "max" );
			counter.Disabled = entity.Integer( "StartDisabled" ) != 0;
		}
	}

	private sealed class TimerLoader : LogicLoader<MapTimer>
	{
		protected override void Configure( MapTimer timer, MapEntity entity )
		{
			timer.Interval = entity.Number( "RefireTime" );
			timer.Disabled = entity.Integer( "StartDisabled" ) != 0;
		}
	}

	private sealed class CaseLoader : LogicLoader<MapCase>
	{
		protected override void Configure( MapCase logic, MapEntity entity )
		{
			for ( int i = 1; i <= 16; ++i )
				if ( entity.Get( $"Case{i:D2}" ) is { Length: > 0 } value )
					logic.Cases.Add( new() { Index = i, Value = value } );
		}
	}
}
