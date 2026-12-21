using Sandbox;
using Sandbox.Html;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace UnrealEngine2.Base;

internal sealed class KarmaRig
{
	record struct Shape( Vector3 Center, Vector3 Axis, float Radius );
	record struct Part( string Bone, float Mass, float LinearDamping, float AngularDamping, Shape[] Shapes );
	record struct Joint( int Child, int Parent, Transform ChildFrame, Transform ParentFrame, bool Hinge, float? Swing, Vector2? Twist );

	public string Name { get; }
	readonly float unitsPerMeter;
	readonly Part[] parts;
	readonly Joint[] joints;
	readonly HashSet<(int A, int B)> exclusions;

	static (int, int) Pair( int a, int b ) => a < b ? (a, b) : (b, a);

	public static IEnumerable<KarmaRig> Read( Stream stream, float massUnit )
	{
		using var text = new StreamReader( stream );
		var root = INode.Parse( text.ReadToEnd() ).Children.First( n => n.Name == "karma" );
		return Children( root, "asset" ).Select( n => new KarmaRig( n, massUnit ) );
	}

	KarmaRig( INode asset, float massUnit )
	{
		Name = Id( asset );
		unitsPerMeter = 1 / float.Parse( asset.GetAttribute( "scale" ), CultureInfo.InvariantCulture );
		var geometry = Children( asset, "geometry" ).ToDictionary( Id, g => Children( g, "primitive" ).Select( p =>
		{
			var tm = Numbers( p, "tm" );
			var axis = p.GetAttribute( "type" ) switch
			{
				"sphere" => Vector3.Zero,
				"sphyl" => Vector( tm, 8 ) * (Number( p, "height" ) * 0.5f),
				var type => throw new InvalidDataException( $"Unsupported Karma primitive {type}." )
			};
			return new Shape( Vector( tm, 12 ), axis, Number( p, "radius" ) );
		} ).ToArray() );
		var models = Children( asset, "model" ).ToDictionary( Id );
		parts = Children( asset, "part" ).Select( part =>
		{
			var model = models[part.GetAttribute( "model" )];
			var physics = Child( model, "dynamics" );
			return new Part( Id( part ), Number( physics, "mass" ) * massUnit, Number( physics, "lin_damp" ), Number( physics, "ang_damp" ),
				model.GetAttribute( "geometry", null ) is { } id ? geometry[id] : [] );
		} ).ToArray();
		var ids = parts.Select( (part, index) => (part.Bone, index) ).ToDictionary( p => p.Bone, p => p.index );
		exclusions = Children( asset, "no_collision" ).Select( n => Pair( ids[n.GetAttribute( "part1" )], ids[n.GetAttribute( "part2" )] ) ).ToHashSet();
		joints = Children( asset, "joint" ).Select( n =>
		{
			var a = n.GetAttribute( "part1" );
			var b = n.GetAttribute( "part2" );
			bool hinge = n.GetAttribute( "type" ) == "hinge";
			float? swing = null;
			Vector2? twist = null;
			if ( hinge && Number( n, "limited" ) != 0 )
				twist = new Vector2( Number( n, "low_limit" ).RadianToDegree(), Number( n, "high_limit" ).RadianToDegree() );
			if ( n.GetAttribute( "type" ) == "skeletal" )
			{
				// ModelBuilder has one swing angle for both axes of the cone.
				swing = Number( n, "cone_type" ) switch
				{
					0 => null,
					2 => MathF.Max( Number( n, "cone_half_angle_x" ), Number( n, "cone_half_angle_y" ) ).RadianToDegree(),
					3 => 0,
					var type => throw new InvalidDataException( $"Unsupported Karma cone mode {type}." )
				};
				twist = Number( n, "twist_type" ) switch
				{
					0 => null,
					1 => new Vector2( -1, 1 ) * Number( n, "twist_half_angle" ).RadianToDegree(),
					2 => Vector2.Zero,
					var type => throw new InvalidDataException( $"Unsupported Karma twist mode {type}." )
				};
			}
			return new Joint( ids[a], ids[b], Frame( n, "1" ), Frame( n, "2" ), hinge, swing, twist );
		} ).ToArray();
	}

	public void Build( ModelBuilder builder, string[] bones, Transform[] poses, float units, bool[] included = null )
	{
		var indices = parts.Select( p => Array.FindIndex( bones, bone => string.Equals( bone, p.Bone, StringComparison.OrdinalIgnoreCase ) ) ).ToArray();
		if ( indices.Contains( -1 ) ) return;
		float scale = units * unitsPerMeter;
		var surface = Surface.FindByName( "flesh" );
		var bodies = new int[parts.Length];
		Array.Fill( bodies, -1 );
		int bodyCount = 0;
		for ( int i = 0; i < parts.Length; i++ )
		{
			var part = parts[i];
			if ( part.Shapes.Length == 0 || (included is not null && !included[indices[i]]) ) continue;
			bodies[i] = bodyCount++;
			var body = builder.AddBody( part.Mass, surface, bones[indices[i]] ).SetBindPose( poses[indices[i]] )
				.SetDamping( part.LinearDamping, part.AngularDamping );
			foreach ( var shape in part.Shapes )
			{
				if ( shape.Axis == Vector3.Zero ) body.AddSphere( new Sphere( shape.Center * scale, shape.Radius * scale ) );
				else body.AddCapsule( new Capsule( (shape.Center - shape.Axis) * scale, (shape.Center + shape.Axis) * scale, shape.Radius * scale ) );
			}
		}
		var remainingExclusions = new HashSet<(int, int)>( exclusions );
		var parents = joints.ToDictionary( j => j.Child, j => j.Parent );
		foreach ( var joint in joints )
		{
			if ( bodies[joint.Child] < 0 ) continue;
			int parent = joint.Parent;
			// Karma allows dynamic bones without collision geometry. Keep their visual bones and
			// connect the physical limbs across them, since a shapeless ModelPhysics body has zero mass.
			while ( bodies[parent] < 0 && parents.TryGetValue( parent, out var next ) ) parent = next;
			if ( bodies[parent] < 0 ) continue;
			bool collide = !remainingExclusions.Remove( Pair( joint.Child, parent ) );
			var a = joint.ChildFrame;
			a.Position *= scale;
			var b = joint.ParentFrame;
			// Some meshes reuse the same rig with different limb lengths. Both frames must meet on this skeleton.
			if ( parent != joint.Parent )
				b.Rotation = poses[indices[parent]].Rotation.Inverse * poses[indices[joint.Parent]].Rotation * b.Rotation;
			b.Position = poses[indices[parent]].PointToLocal( poses[indices[joint.Child]].PointToWorld( a.Position ) );
			if ( joint.Hinge )
			{
				var hinge = builder.AddHingeJoint( bodies[joint.Child], bodies[parent], a, b, collide );
				// The hinge measures the parent relative to the child, opposite to the authored bend.
				if ( joint.Twist is { } twist ) hinge.WithTwistLimit( -twist.y, -twist.x );
			}
			else if ( joint.Swing == 0 && joint.Twist == Vector2.Zero )
			{
				builder.AddFixedJoint( bodies[joint.Child], bodies[parent], a, b, collide );
			}
			else
			{
				var ball = builder.AddBallJoint( bodies[joint.Child], bodies[parent], a, b, collide );
				if ( joint.Swing is { } swing ) ball.WithSwingLimit( swing );
				if ( joint.Twist is { } twist ) ball.WithTwistLimit( twist.x, twist.y );
			}
		}
		foreach ( var (a, b) in remainingExclusions )
		{
			if ( bodies[a] >= 0 && bodies[b] >= 0 )
				builder.AddCollisionExclusion( bodies[a], bodies[b] );
		}
	}

	static Transform Frame( INode n, string suffix ) => new( Vector( Numbers( n, "pos" + suffix ) ),
		Rotation.LookAt( Vector( Numbers( n, "orthogonal_axis" + suffix ) ), -Vector( Numbers( n, "primary_axis" + suffix ) ) ) );
	static IEnumerable<INode> Children( INode n, string name ) => n.Children.Where( c => c.Name == name );
	static INode Child( INode n, string name ) => n.Children.First( c => c.Name == name );
	static string Id( INode node ) => node.GetAttribute( "id" );
	static float Number( INode n, string key ) => float.Parse( Child( n, key ).InnerHtml, CultureInfo.InvariantCulture );
	static float[] Numbers( INode n, string key ) => Child( n, key ).InnerHtml.Split( ',' ).Select( x => float.Parse( x, CultureInfo.InvariantCulture ) ).ToArray();
	static Vector3 Vector( float[] v, int i = 0 ) => new( v[i], -v[i + 1], v[i + 2] );
}
