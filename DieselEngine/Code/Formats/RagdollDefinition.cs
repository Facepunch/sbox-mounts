namespace Diesel;

/// <summary>Authored dormant corpse bodies and their constraints, independent of living collision.</summary>
sealed class RagdollDefinition
{
	internal sealed record Shape( string Name, string Type, float Mass );
	internal sealed record Body( string Name, string Bone, float LinearDamping, float AngularDamping, Shape[] Shapes );
	internal sealed record Joint( string Name, string Type, string A, string B, string Pivot, string Axis, string Plane,
		float Min, float Max, float ConeY, float ConeZ );
	public Body[] Bodies { get; }
	public Joint[] Joints { get; }

	public RagdollDefinition( XmlNode obj )
	{
		Bodies = (obj.Element( "bodies" )?.Elements( "body" ) ?? [])
			.Where( b => b.Attribute( "template" ) == "corpse" || b.Attribute( "collision_class" ) == "ragdoll" )
			.Select( b => new Body( b.Attribute( "name" ),
				b.Elements( "object" ).FirstOrDefault( o => o.Attribute( "collision_type" ) is null )?.Attribute( "name" ),
				EffectDefinition.Number( b, "lin_damping" ), EffectDefinition.Number( b, "ang_damping" ),
				b.Elements( "object" ).Where( o => o.Attribute( "collision_type" ) is not null )
					.Select( o => new Shape( o.Attribute( "name" ), o.Attribute( "collision_type" ),
						EffectDefinition.Number( o, "mass", 1 ) ) ).ToArray() ) ).ToArray();
		var names = Bodies.Select( b => b.Name ).ToHashSet();
		Joints = (obj.Element( "constraints" )?.Elements( "constraint" ) ?? []).Select( j =>
		{
			string S( string key ) => j.Elements( "param" ).Select( p => p.Attribute( key ) ).FirstOrDefault( v => v is not null );
			float N( string key ) => EffectDefinition.Number( j.Elements( "param" ).FirstOrDefault( p => p.Attribute( key ) is not null ), key );
			bool hinge = j.Attribute( "type" ) == "limited_hinge";
			return new Joint( j.Attribute( "name" ), j.Attribute( "type" ), S( "body_a" ), S( "body_b" ),
				S( "pivot" ), S( hinge ? "axis" : "twist_axis" ), S( "plane_axis" ),
				N( hinge ? "min_angle" : "twist_min" ), N( hinge ? "max_angle" : "twist_max" ), N( "cone_y" ), N( "cone_z" ) );
		} ).Where( j => names.Contains( j.A ) && names.Contains( j.B ) ).ToArray();
	}

	public string Validate()
	{
		if ( Bodies.Length == 0 ) return "No authored corpse bodies.";
		if ( Bodies.Any( b => string.IsNullOrEmpty( b.Bone ) || b.Shapes.Length == 0 || b.LinearDamping < 0 || b.AngularDamping < 0
			|| b.Shapes.Any( s => s.Mass <= 0 || s.Type is not ("sphere" or "capsule" or "box" or "convex" or "mesh") ) ) )
			return "Incomplete or unsupported corpse body.";
		if ( Bodies.Select( b => b.Name ).Distinct().Count() != Bodies.Length || Bodies.Select( b => b.Bone ).Distinct().Count() != Bodies.Length )
			return "Duplicate body name or skeletal binding.";
		if ( Joints.Length != Bodies.Length - 1 || Joints.Any( j => j.Type is not ("ragdoll" or "limited_hinge") || j.Min > j.Max
			|| j.Min < -180 || j.Max > 180 || j.ConeY < 0 || j.ConeZ < 0 ) ) return "Unsupported constraint graph or limits.";
		var reached = new HashSet<string> { Bodies[0].Name };
		for ( int i = 0; i < Bodies.Length; i++ )
			foreach ( var j in Joints )
				if ( reached.Contains( j.A ) || reached.Contains( j.B ) ) { reached.Add( j.A ); reached.Add( j.B ); }
		return reached.Count == Bodies.Length ? null : "Disconnected corpse bodies.";
	}
}
