namespace IdTech3.jedi;

public static partial class GhoulRagdoll
{
	private static Plan Fitted( GlaSkeleton skeleton, GlmMesh.Surface[] surfaces, GhoulPhysicsProfiles.Profile profile )
	{
		var names = skeleton.Bones.Select( ( b, i ) => (b.Name, i) ).ToDictionary( p => p.Name, p => p.i, StringComparer.OrdinalIgnoreCase );
		foreach ( var joint in profile.Joints )
			if ( !names.ContainsKey( joint.Bone ) || joint.Parent != null && !profile.Joints.Any( j => j.Bone.Equals( joint.Parent, StringComparison.OrdinalIgnoreCase ) ) )
				throw new System.IO.InvalidDataException( $"Invalid {profile.Name} physics bone/parent: {joint.Bone}/{joint.Parent}" );
		if ( profile.Joints.Select( j => j.Bone ).Distinct( StringComparer.OrdinalIgnoreCase ).Count() != profile.Joints.Length )
			throw new System.IO.InvalidDataException( "Duplicate physics bone in " + profile.Name );
		var fixedBones = profile.Joints.Where( j => j.Swing == 0 && j.Min == 0 && j.Max == 0 && j.Parent != null ).ToDictionary( j => names[j.Bone], j => names[j.Parent] );
		string ResolveParent( string bone )
		{
			if ( bone == null )
				return null;
			int i = names[bone];
			while ( fixedBones.TryGetValue( i, out var next ) )
				i = next;
			return skeleton.Bones[i].Name;
		}

		var definitions = profile.Joints.Where( j => !fixedBones.ContainsKey( names[j.Bone] ) ).Select( j => j with { Parent = ResolveParent( j.Parent ) } ).ToArray();
		var selected = definitions.Select( j => names[j.Bone] ).ToHashSet();
		int root = names[profile.Joints.Single( j => j.Parent == null ).Bone];
		var groups = selected.ToDictionary( i => i, _ => new List<Vector3>() );
		var vertices = surfaces.SelectMany( s => s.Vertices ).ToArray();
		var direct = selected.ToDictionary( i => i, i => vertices.Count( v => v.Bones[Array.IndexOf( v.Weights, v.Weights.Max() )] == i ) );
		foreach ( var v in vertices )
		{
			int owner = v.Bones[Array.IndexOf( v.Weights, v.Weights.Max() )];
			if ( !selected.Contains( owner ) )
			{
				int child = selected.FirstOrDefault( i => skeleton.Bones[i].Parent == owner && direct[i] == 0, -1 );
				if ( child >= 0 )
					owner = child;
			}

			while ( owner >= 0 && !selected.Contains( owner ) )
				owner = fixedBones.TryGetValue( owner, out var target ) ? target : skeleton.Bones[owner].Parent;
			groups[owner >= 0 ? owner : root].Add( GhoulCharacter.ModelRotation * v.Position );
		}

		var parts = new List<Part>();
		var pending = definitions.ToList();
		while ( pending.Count > 0 )
		{
			var joint = pending.FirstOrDefault( j => j.Parent == null || parts.Any( p => skeleton.Bones[p.Bone].Name.Equals( j.Parent, StringComparison.OrdinalIgnoreCase ) ) );
			if ( joint == null )
				throw new System.IO.InvalidDataException( "Cyclic physics profile " + profile.Name );
			pending.Remove( joint );
			int bone = names[joint.Bone], parent = joint.Parent == null ? -1 : parts.FindIndex( p => p.Bone == names[joint.Parent] );
			var bind = BoneBind( skeleton, bone );
			var points = groups[bone];
			var bounds = points.Count > 0 ? BBox.FromPoints( points ) : new BBox( bind.Position - Vector3.One * .5f, bind.Position + Vector3.One * .5f );
			var size = bounds.Size;
			var dimensions = new[]
			{
				(size.x, Vector3.Forward),
				(size.y, Vector3.Left),
				(size.z, Vector3.Up)
			}.OrderByDescending( d => d.Item1 ).ToArray();
			float radius = MathF.Max( .25f, MathF.Min( dimensions[1].Item1, dimensions[2].Item1 ) * (profile.Name == "SandCreature" ? .25f : .45f) );
			radius = MathF.Min( radius, MathF.Max( dimensions[0].Item1 * .3f, .25f ) );
			var offset = dimensions[0].Item2 * MathF.Max( 0, dimensions[0].Item1 * .5f - radius );
			Vector3 Local( Vector3 v ) => bind.Rotation.Inverse * (v - bind.Position);
			Vector3[][] hulls = null;
			if ( (profile.Mechanical || profile.Name == "ArmoredBiped") && points.Count >= 4 )
			{
				// R2/R5 animate both legs with one bone. Separate left/right shapes preserve the gap under the body.
				var clouds = joint.Bone is "lr_legs" or "lr_feet" ? new[]
				{
					points.Where(v => v.y >= 0).ToArray(),
					points.Where(v => v.y < 0).ToArray()
				}

				: new[]
				{
					points.ToArray()
				};
				hulls = clouds.Where( c => c.Length >= 4 ).Select( c =>
				{
					var b = BBox.FromPoints( c );
					var result = c.ToList();
					// Supply volume for a truly planar hard-surface export.
					if ( MathF.Min( b.Size.x, MathF.Min( b.Size.y, b.Size.z ) ) < .05f )
					{
						var axis = b.Size.x < .05f ? Vector3.Forward : b.Size.y < .05f ? Vector3.Left : Vector3.Up;
						result = c.SelectMany( p => new[] { p - axis * .05f, p + axis * .05f } ).ToList();
					}

					if ( profile.Name == "ArmoredBiped" )
						result = result.Select( p => b.Center + (p - b.Center) * .85f ).ToList();
					return result.Select( Local ).Distinct().ToArray();
				} ).ToArray();
			}

			parts.Add( new Part( bone, parent, bind, Local( bounds.Center - offset ), Local( bounds.Center + offset ), radius, MathF.Max( 1, points.Count ), joint.Hinge, joint.Swing, joint.Min, joint.Max, joint.Axis, hulls ) );
		}

		// Keep auxiliary IK bones from having extreme mass ratios against the main shell.
		float minimum = parts.Max( p => p.Mass ) * .12f;
		parts = parts.Select( p => p with { Mass = MathF.Max( p.Mass, minimum ) } ).ToList();
		float total = parts.Sum( p => p.Mass );
		return new Plan( profile.Name, parts.Select( p => p with { Mass = p.Mass * profile.Mass / total } ).ToArray(), profile.Mechanical );
	}
}
