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

	private sealed class ScriptedSequenceLoader : LogicLoader<MapScriptedSequence>
	{
		protected override void Configure( MapScriptedSequence script, MapEntity entity )
		{
			script.Sequence = entity.Get( "m_iszPlay" );
			script.PostSequence = entity.Get( "m_iszPostIdle" );
		}
	}

	private sealed class FadeLoader : LogicLoader<MapFade>
	{
		protected override void Configure( MapFade fade, MapEntity entity )
		{
			MakeNetworkRoot( fade.GameObject );
			var flags = entity.Integer( "spawnflags" );
			var tint = entity.Vector( "rendercolor" ) / 255f;
			fade.Tint = new Color( tint.x, tint.y, tint.z, entity.Number( "renderamt", 255 ) / 255f );
			fade.FadeIn = (flags & 1) != 0;
			fade.OnlyActivator = (flags & 4) != 0;
			fade.StayOut = (flags & 8) != 0;
			fade.Duration = entity.Number( "duration" );
			fade.Hold = entity.Number( "holdtime" );
		}
	}

	private sealed class FixedConstraintLoader : LogicLoader<MapFixedConstraint>
	{
		protected override void Configure( MapFixedConstraint constraint, MapEntity entity )
		{
			var flags = entity.Integer( "spawnflags" );
			var joint = constraint.GameObject.AddComponent<FixedJoint>( false );
			joint.EnableCollision = (flags & 1) == 0;
			joint.BreakForce = entity.Number( "forcelimit" ) * 0.45359237f;
			joint.BreakTorque = entity.Number( "torquelimit" ) * 0.45359237f;
			joint.LinearFrequency = joint.AngularFrequency = 0;
			constraint.Joint = joint;
			constraint.Enabled = (flags & 4) == 0;
		}
	}

	private sealed class PhysicsConverterLoader : LogicLoader<MapPhysicsConverter>
	{
		protected override void Configure( MapPhysicsConverter converter, MapEntity entity )
		{
			var flags = entity.Integer( "spawnflags" );
			converter.StartAsleep = (flags & 1) != 0;
			converter.Debris = (flags & 2) != 0;
			converter.MassOverride = entity.Number( "massoverride" );
		}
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

	private sealed class CompareLoader : LogicLoader<MapCompare>
	{
		protected override void Configure( MapCompare compare, MapEntity entity )
		{
			compare.Value = entity.Number( "InitialValue" );
			compare.CompareValue = entity.Number( "CompareValue" );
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
