namespace IdTech3.jedi;
/// <summary>Physics roles are explicit for shipped special rigs; a players/ path alone does not imply a ragdoll.</summary>
public static class GhoulPhysicsProfiles
{
	public sealed record Joint( string Bone, string Parent, bool Hinge = false, float Swing = 30, float Min = -20, float Max = 20, Vector3? Axis = null );
	public sealed record Profile( string Name, float Mass, bool Mechanical, Joint[] Joints );
	private static readonly HashSet<string> RigidModels = new( StringComparer.OrdinalIgnoreCase )
	{
		"lambdashuttle",
		"z-95",
		"x-wing",
		"tie_bomber",
		"tie_fighter",
		"swoop",
		"rocks"
	};
	public static string ModelName( string source )
	{
		var path = JediMount.Normalize( source );
		if ( path?.StartsWith( "models/players/" ) != true )
			return null;
		return path["models/players/".Length..].Split( '/' )[0];
	}

	public static bool IsRigid( string source ) => ModelName( source ) is string name && RigidModels.Contains( name );
	public static Profile Find( string source, GlaSkeleton skeleton )
	{
		var name = ModelName( source );
		return name switch
		{
			"atst" => Walker(),
			"assassin_droid" => Biped( "AssassinDroid", 110, true, skeleton ),
			"protocol" => Biped( "ProtocolDroid", 75, true, skeleton ),
			"saber_droid" => Biped( "SaberDroid", 120, true, skeleton ),
			"hazardtrooper" or "rockettrooper" => Biped( "ArmoredBiped", 100, false, skeleton ),
			"r2d2" or "r5d2" => Astromech(),
			"probe" => Probe( skeleton ),
			"gonk" => new( "GonkDroid", 65, true, [new( "body", null ), new( "rtibia", "body", true, Min: -25, Max: 25, Axis: Vector3.Left ), new( "rtalus", "rtibia", true, Min: -15, Max: 15, Axis: Vector3.Left ), new( "ltibia", "body", true, Min: -25, Max: 25, Axis: Vector3.Left ), new( "ltalus", "ltibia", true, Min: -15, Max: 15, Axis: Vector3.Left )] ),
			"interrogator" => new( "InterrogatorDroid", 25, true, [new( "pelvis", null ), new( "left_arm", "pelvis" ), new( "right_arm", "pelvis" ), new( "cranium", "pelvis", Swing: 20 ), new( "cranial_arm", "cranium" ), new( "claw", "cranial_arm", true, Min: -20, Max: 20, Axis: Vector3.Left )] ),
			"sentry" => new( "SentryDroid", 35, true, new[] { new Joint( "base_Bone01", null ) }.Concat( Enumerable.Range( 1, 6 ).Select( i => new Joint( "Bone_fin" + i, "base_Bone01", Swing: 20, Min: -10, Max: 10 ) ) ).ToArray() ),
			"howler" => Creature( "Howler", 100, skeleton, "Spine_01 Spine_03 Head_Bone L_Upper_Arm L_Lower_Arm L_Hand R_Arm_Upper R_Arm_Lower R_Hand L_Upper_Leg L_Lower_Leg L_Foot L_Heel R_Upper_Leg R_Lower_Leg R_Foot R_Heel Tail_01 Tail_05 Tail_09 Tail_13" ),
			"wampa" => Biped( "Wampa", 250, false, skeleton ),
			"tauntaun" => Creature( "Tauntaun", 200, skeleton, "lower_spine upper_spine neck_bone head_bone L_arm_upper L_arm_lower L_hand_bone R_arm_upper R_arm_lower R_hand_bone L_upper_leg L_lower_leg L_foot L_heel_bone R_leg_upper R_lower_leg R_foot R_heel_bone tail_01 tail_03" ),
			"sand_creature" => Creature( "SandCreature", 500, skeleton, "Spine01 Spine03 Spine05 Spine06 Head L_Upper01 L_Upper03 R_Upper01 R_Upper03 L_Bottom01 L_Bottom03 R_Bottom01 R_Bottom03" ),
			"marka_ragnos" => Creature( "MarkaRagnos", 180, skeleton, "upper_lumbar thoracic cranium L_Upper_Arm L_Lower_Arm L_Hand_Bone R_Upper_Arm R_Lower_Arm R_Hand_Bone Tail_01 Tail_03 Tail_05" ),
			"rancor" or "mutant_rancor" => null, // Existing geometry-fitted creature fallback, never the humanoid template.
			_ => null
		};
	}

	private static Profile Biped( string profile, float mass, bool metal, GlaSkeleton skeleton )
	{
		var names = skeleton.Bones.Select( b => b.Name ).ToHashSet( StringComparer.OrdinalIgnoreCase );
		string Pick( params string[] candidates ) => candidates.FirstOrDefault( names.Contains );
		var joints = new List<Joint>();
		void Add( string bone, string parent, bool hinge = false, float swing = 30, float min = -20, float max = 20, Vector3? axis = null )
		{
			if ( bone != null )
				joints.Add( new( bone, parent, hinge, swing, min, max, axis ) );
		}

		string root = Pick( "pelvis" );
		Add( root, null );
		string lower = Pick( "lower_lumbar" ), upper = Pick( "upper_lumbar" ), chest = Pick( "thoracic" ), head = Pick( "cranium" );
		bool rigidTorso = profile == "ArmoredBiped" && chest == null && head == null;
		Add( lower, root, swing: rigidTorso ? 0 : 15, min: rigidTorso ? 0 : -10, max: rigidTorso ? 0 : 10 );
		Add( upper, lower ?? root, swing: rigidTorso ? 0 : 15, min: rigidTorso ? 0 : -10, max: rigidTorso ? 0 : 10 );
		Add( chest, upper ?? lower ?? root, swing: 15, min: -10, max: 10 );
		Add( head, chest ?? upper ?? lower ?? root, swing: 30, min: -40, max: 40 );
		foreach ( string side in new[]
		{
			"l",
			"r"
		}

		)
		{
			string arm = Pick( side + "humerus" ), elbow = Pick( side + "radius" ), hand = Pick( side + "hand", side == "r" ? "Wrist_Bone" : null );
			string armParent = chest ?? upper ?? root;
			if ( arm != null )
			{
				int owner = Array.FindIndex( skeleton.Bones, b => b.Name.Equals( arm, StringComparison.OrdinalIgnoreCase ) );
				for ( int p = skeleton.Bones[owner].Parent; p >= 0; p = skeleton.Bones[p].Parent )
					if ( joints.Any( j => j.Bone.Equals( skeleton.Bones[p].Name, StringComparison.OrdinalIgnoreCase ) ) )
					{
						armParent = skeleton.Bones[p].Name;
						break;
					}
			}

			Add( arm, armParent, swing: 65, min: -35, max: 35 );
			Add( elbow, arm, true, min: -10, max: 125, axis: -Vector3.Left );
			Add( hand, elbow, swing: 20, min: -15, max: 15 );
			string thigh = Pick( side + "femurYZ", side + "femer", side + "femur", side == "l" ? "Left_Thigh_Bone" : "Right_Thigh_Bone" );
			string shin = Pick( side + "tibia" ), foot = Pick( side + "talus" );
			Add( thigh, root, swing: 45, min: -20, max: 20 );
			Add( shin, thigh, true, min: -5, max: 125, axis: Vector3.Left );
			Add( foot, shin, true, min: -25, max: 25, axis: Vector3.Left );
			// These IK exports keep heels/toes as siblings of the leg. Give them a fixed physical link to the foot.
			foreach ( string extra in new[]
			{
				side == "l" ? "Left_heel_bone" : "Right_heel_bone",
				side == "l" ? "L_foot_bone" : "R_foot_bone",
				side == "l" ? "left_foot_bone" : "Right_foot_bone",
				side + "tarsal"
			}.Distinct( StringComparer.OrdinalIgnoreCase ) )
				if ( names.Contains( extra ) && foot != null && !IsDescendant( skeleton, extra, foot ) )
					Add( extra, foot, swing: 0, min: 0, max: 0 );
		}

		return new( profile, mass, metal, joints.ToArray() );
	}

	private static bool IsDescendant( GlaSkeleton skeleton, string bone, string ancestor )
	{
		int i = Array.FindIndex( skeleton.Bones, b => b.Name.Equals( bone, StringComparison.OrdinalIgnoreCase ) );
		for ( ; i >= 0; i = skeleton.Bones[i].Parent )
			if ( skeleton.Bones[i].Name.Equals( ancestor, StringComparison.OrdinalIgnoreCase ) )
				return true;
		return false;
	}

	private static Profile Astromech() => new( "Astromech", 50, true, [new( "body", null ), new( "cranium", "body", true, Min: -70, Max: 70, Axis: Vector3.Up ), new( "m_leg", "body", true, Min: -15, Max: 15, Axis: Vector3.Left ), new( "m_foot", "m_leg", true, Min: -15, Max: 15, Axis: Vector3.Left ), new( "lr_legs", "body", true, Min: -25, Max: 25, Axis: Vector3.Left ), new( "lr_feet", "lr_legs", true, Min: -20, Max: 20, Axis: Vector3.Left )] );
	private static Profile Walker()
	{
		var joints = new List<Joint>
		{
			new("pelvis", null),
			new("cranium", "pelvis", Swing: 15, Min: -25, Max: 25)
		};
		foreach ( string side in new[]
		{
			"l",
			"r"
		}

		)
		{
			joints.Add( new( side + "_femur", "pelvis", true, Min: -45, Max: 45, Axis: Vector3.Left ) );
			joints.Add( new( side + "_tibia", side + "_femur", true, Min: -60, Max: 60, Axis: Vector3.Left ) );
			joints.Add( new( side + "_talus", side + "_tibia", true, Min: -45, Max: 45, Axis: Vector3.Left ) );
			joints.Add( new( side + "_tarsal", side + "_talus", true, Min: -25, Max: 25, Axis: Vector3.Left ) );
		}

		return new( "Walker", 1200, true, joints.ToArray() );
	}

	private static Profile Probe( GlaSkeleton skeleton )
	{
		var joints = new List<Joint>
		{
			new("pelvis", null),
			new("cranium", "pelvis", Swing: 15),
			new("gun_bass", "pelvis", Swing: 20)
		};
		var selected = skeleton.Bones.Where( b => b.Name.StartsWith( "arm_", StringComparison.OrdinalIgnoreCase ) ).Select( b => b.Name ).ToHashSet( StringComparer.OrdinalIgnoreCase );
		foreach ( int i in skeleton.Order.Where( i => selected.Contains( skeleton.Bones[i].Name ) ) )
		{
			var b = skeleton.Bones[i];
			string parent = selected.Contains( skeleton.Bones[b.Parent].Name ) ? skeleton.Bones[b.Parent].Name : "pelvis";
			joints.Add( new( b.Name, parent, Swing: 35, Min: -15, Max: 15 ) );
		}

		return new( "ProbeDroid", 90, true, joints.ToArray() );
	}

	private static Profile Creature( string name, float mass, GlaSkeleton skeleton, string bones )
	{
		var selected = bones.Split( ' ' ).ToHashSet( StringComparer.OrdinalIgnoreCase );
		int root = Array.FindIndex( skeleton.Bones, b => b.Name.Equals( bones.Split( ' ' )[0], StringComparison.OrdinalIgnoreCase ) );
		var result = new List<Joint>
		{
			new(skeleton.Bones[root].Name, null)
		};
		foreach ( int i in skeleton.Order.Where( i => i != root && selected.Contains( skeleton.Bones[i].Name ) ) )
		{
			int parent = skeleton.Bones[i].Parent;
			while ( parent >= 0 && !selected.Contains( skeleton.Bones[parent].Name ) )
				parent = skeleton.Bones[parent].Parent;
			// IK leg/foot roots are separate in the export; connect them to the actual anatomical segment.
			string b = skeleton.Bones[i].Name, p = parent >= 0 ? skeleton.Bones[parent].Name : skeleton.Bones[root].Name;
			if ( b is "L_Foot" or "L_foot" )
				p = selected.Contains( "L_Lower_Leg" ) ? "L_Lower_Leg" : "L_lower_leg";
			if ( b is "R_Foot" or "R_foot" )
				p = selected.Contains( "R_Lower_Leg" ) ? "R_Lower_Leg" : "R_lower_leg";
			if ( b.Contains( "Heel", StringComparison.OrdinalIgnoreCase ) )
				p = b.StartsWith( "L", StringComparison.OrdinalIgnoreCase ) ? (selected.Contains( "L_Foot" ) ? "L_Foot" : "L_foot") : (selected.Contains( "R_Foot" ) ? "R_Foot" : "R_foot");
			result.Add( new( b, p, Swing: 40, Min: -25, Max: 25 ) );
		}

		return new( name, mass, false, result.ToArray() );
	}
}
