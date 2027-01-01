using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Prey.Formats;
using Prey.Maps;

namespace Prey;

/// <summary>
/// The foam that can be on a kind of body, as the game has it: one skin that lies around all of it. Here it's known for every
/// point of it where it is when it's all there, and where in the body it comes from, so that it can grow anywhere.
/// </summary>
internal sealed class GlooShape
{
	const string Characters = "Objects/Characters/";

	/// <summary>Whom the game has foam for, and where.</summary>
	static readonly Dictionary<string, (string Skin, string Material)> known = new()
	{
		["mimic"] = ("Aliens/Mimic/MimicGoo01", "Aliens/Mimic/Mimic01_Gloo"),
		["phantom"] = ("Aliens/Phantom/PhantomGoo01", "Aliens/Phantom/Phantom01_Gloo"),
		["nightmare"] = ("Aliens/Nightmare/NightmareGoo01", "Aliens/Nightmare/Nightmare01_Gloo"),
		["poltergeist"] = ("Aliens/Poltergeist/Poltergeist01_Goo", "Aliens/Poltergeist/Poltergeist01_Goo"),
		["weaver"] = ("Aliens/Weaver/Weaver01_Goo", "Aliens/Weaver/Weaver01_Goo"),
		["telepath"] = ("Aliens/Telepath/Telepath01_Goo", "Aliens/Telepath/Telepath_Gloo01"),
		["genmale"] = ("Humans/GenMale/GenMale01_Goo", "Humans/GenMale/GenMale01_Goo"),
		["genfemale"] = ("Humans/GenFemale/GenFemale01_Goo", "Humans/GenFemale/GenFemale01_Goo"),
		["largemale"] = ("Humans/LargeMale/LargeMale01_Goo", "Humans/LargeMale/LargeMale01_Goo"),
		["turret"] = ("Robots/Turret/TurretGoo01", "Robots/Turret/Turret_Gloo01"),
		["operator"] = ("Robots/Operator/OperatorGoo01", "Robots/Operator/Operator01_Gloo"),
	};

	public string Name { get; private init; }
	public string[] Bones { get; private init; }
	public int[] Parents { get; private init; }
	public Transform[] Bind { get; private init; }
	public TyphonModel.Vertex[] Vertices { get; private init; }
	public int[] Indices { get; private init; }

	/// <summary>Where in the body each point of it grows from.</summary>
	public Vector3[] Roots { get; private set; }
	public BBox Bounds { get; private set; }
	public Material Material { get; private set; }

	static readonly Dictionary<string, Task<GlooShape>> shapes = new();

	internal static string Of( BaseNpc npc ) => npc switch
	{
		Typhon typhon => typhon.Kind?.Rig.Id,
		Person person => person.Who?.Rig.Id,
		Robot robot => robot.Kind is not { } kind ? null : kind.Rig.Id == "turret" ? "turret" : "operator",
		_ => null,
	};

	/// <summary>The foam for somebody, or null when there's none that would go on them.</summary>
	internal static Task<GlooShape> For( PreyGameMount host, BaseNpc npc, Model model )
	{
		var rig = npc switch { Typhon typhon => typhon.Kind?.Rig, Person person => person.Who?.Rig, Robot robot => robot.Kind?.Rig, _ => null };
		if ( rig is not null )
		{
			if ( !known.ContainsKey( Of( npc ) ) )
				return Task.FromResult<GlooShape>( null );
			var key = $"{Of( npc )}|{rig.Id}";
			var kind = Of( npc );
			return Once( key, host, () => Read( host, kind, host.GetSource( rig ) ) );
		}
		// Somebody else's: the game's own for people, brought over to their bones
		if ( !model.IsValid() )
			return Task.FromResult<GlooShape>( null );
		var bones = model.Bones.AllBones.Select( x => (x.Name, Parent: x.Parent?.Index ?? -1, x.LocalTransform) ).ToArray();
		return Once( $"other|{model.ResourcePath ?? model.Name}", host, () => Brought( Read( host, "genmale", host.GetSource( PersonRigs.All.First( x => x.Id == "genmale" ) ) ), bones ) );
	}

	static Task<GlooShape> Once( string key, PreyGameMount host, Func<GlooShape> read )
	{
		if ( !shapes.TryGetValue( key, out var task ) || task.IsFaulted || task.IsCanceled || task.IsCompleted && task.Result is { } made && !made.Material.IsValid() )
			shapes[key] = task = Load( host, key, read );
		return task;
	}

	static async Task<GlooShape> Load( PreyGameMount host, string key, Func<GlooShape> read )
	{
		GlooShape shape = null;
		(TextureData Color, TextureData Surface) paint = default;
		await GameTask.RunInThreadAsync( () =>
		{
			shape = read();
			if ( shape is null )
				return;
			var file = $"{Characters}{known[shape.Name].Material}.mtl";
			var from = MaterialFile.Read( host.Files.Read( file ), file ).First( x => x.Drawn );
			// As it is once it has set, which it does at once here
			string Map( params string[] names ) => names.Select( x => from.Maps.TryGetValue( x, out var map ) ? map.Path : null ).FirstOrDefault( x => x is not null && host.Files.Exists( x ) );
			string color = Map( "Custom", "Diffuse" ), normals = Map( "[1] Custom", "Bumpmap" );
			paint = (color is null ? null : host.ReadTexture( color, () => TextureData.Read( host, color, 1024 ) ),
				normals is null ? null : host.ReadTexture( $"{normals}|gloo", () => host.Remember( $"{normals}|gloo", () => TextureData.ReadSurface( host, normals, 90, 1024 ) ) ));
		} );
		await GameTask.MainThread();
		if ( shape is null )
			return null;
		var material = Material.Create( $"prey_gloo_{key.GetHashCode():x}", "shaders/complex.shader" );
		material.Set( "g_tColor", host.UseTexture( paint.Color ) ?? Defaults.White );
		material.Set( "g_tNormal", host.UseTexture( paint.Surface ) ?? Defaults.FlatNormal );
		material.Set( "g_tAmbientOcclusion", Defaults.White );
		material.Set( "g_tMetalness", Defaults.Black );
		material.Set( "g_flMetalness", 0f );
		material.Set( "g_vColorTint", new Vector3( 0.88f, 0.85f, 0.78f ) );
		material.Set( "g_vTexCoordScale", Vector2.One );
		material.SetFeature( "F_RENDER_BACKFACES", 1 );
		shape.Material = material;
		return shape;
	}

	static GlooShape Read( PreyGameMount host, string kind, RigSource rig )
	{
		var path = $"{Characters}{known[kind].Skin}.skin";
		if ( host.Files.Read( path + "m" ) is not { } data || host.Files.Read( path ) is not { } skeleton )
			return null;
		var skin = SkinFile.Read( data );
		var bones = SkeletonFile.Read( skeleton ).Bones.Select( x => Math.Max( rig.IndexOf( x.Name ), 0 ) ).ToArray();
		var shape = new GlooShape
		{
			Name = kind, Bones = rig.Names, Parents = rig.Parents, Bind = rig.Bind, Indices = Array.ConvertAll( skin.Indices, x => (int)x ),
			Vertices = Array.ConvertAll( skin.Vertices, from => new TyphonModel.Vertex
			{
				Position = Space.Point( from.Position ), Normal = Space.Direction( from.Normal ).Normal, Tangent = new Vector4( Space.Direction( from.Tangent ).Normal, from.Side ),
				TexCoord0 = new Vector4( from.Uv.X, from.Uv.Y, 0, 0 ), TexCoord1 = new Vector4( from.Uv.X, from.Uv.Y, 0, 0 ), Color = new Color32( 255, 255, 255, 255 ),
				Bones = new Color32( (byte)bones[from.Bone0], (byte)bones[from.Bone1], (byte)bones[from.Bone2], (byte)bones[from.Bone3] ),
				Weights = new Color32( from.Weight0, from.Weight1, from.Weight2, from.Weight3 ),
			} ),
		};
		shape.Finish();
		return shape;
	}

	/// <summary>The bone that has the most say in where a point is.</summary>
	static int Main( in TyphonModel.Vertex vertex )
	{
		var (bones, weights) = (vertex.Bones, vertex.Weights);
		int bone = bones.r, most = weights.r;
		if ( weights.g > most )
			(bone, most) = (bones.g, weights.g);
		if ( weights.b > most )
			(bone, most) = (bones.b, weights.b);
		return weights.a > most ? bones.a : bone;
	}

	void Finish()
	{
		var children = Enumerable.Range( 0, Bones.Length ).ToLookup( x => Parents[x] );
		Roots = new Vector3[Vertices.Length];
		var bounds = BBox.FromPositionAndSize( Vertices[0].Position, 0 );
		for ( int i = 0; i < Roots.Length; i++ )
		{
			var at = Vertices[i].Position;
			bounds = bounds.AddPoint( at );
			int bone = Main( Vertices[i] );
			var from = Bind[bone].Position;
			var best = from;
			foreach ( int child in children[bone] )
			{
				var along = Bind[child].Position - from;
				if ( along.Length is < 1 or > 40 )
					continue;
				var there = from + along * Math.Clamp( (at - from).Dot( along ) / along.LengthSquared, 0, 1 );
				if ( there.Distance( at ) < best.Distance( at ) )
					best = there;
			}
			Roots[i] = best;
		}
		Bounds = bounds;
	}

	// ---- On bones that aren't the game's

	/// <summary>A part of a person: the game's bones that are in it, where it begins and ends there, and what those are called by others.</summary>
	sealed record Limb( string[] Bones, string From, string To, string[] Its, string[] ItsEnd );

	static IEnumerable<Limb> Limbs()
	{
		yield return new Limb( new[] { "root_jnt", "cog_jnt", "hip_jnt", "spine1_jnt" }, "hip_jnt", "spine2_jnt", new[] { "pelvis", "hips" }, new[] { "spine_1", "spine_02", "spine1" } );
		yield return new Limb( new[] { "spine2_jnt" }, "spine2_jnt", "spine4_jnt", new[] { "spine_1", "spine_02", "spine1" }, new[] { "spine_2", "spine_03", "spine2" } );
		yield return new Limb( new[] { "spine3_jnt", "spine4_jnt", "l_clavicle_jnt", "r_clavicle_jnt" }, "spine4_jnt", "neck_jnt", new[] { "spine_2", "spine_03", "spine2" }, new[] { "neck_0", "neck_01", "neck" } );
		yield return new Limb( new[] { "neck_jnt", "neckTwist_jnt", "head_jnt" }, "neck_jnt", "head_jnt", new[] { "neck_0", "neck_01", "neck" }, new[] { "head" } );
		foreach ( var (side, l, L) in new[] { ("l", "_l", "left"), ("r", "_r", "right") } )
		{
			yield return new Limb( new[] { $"{side}_upperArm_jnt", $"{side}_upperArmTop_jnt", $"{side}_upperArmTwist_jnt", $"{side}_upperArmMuscle_jnt" }, $"{side}_upperArm_jnt", $"{side}_lowerArm_jnt",
				new[] { "arm_upper" + l, "upperarm" + l, L + "arm" }, new[] { "arm_lower" + l, "lowerarm" + l, L + "forearm" } );
			yield return new Limb( new[] { $"{side}_lowerArm_jnt", $"{side}_lowerArmTwist_jnt", $"{side}_hand_jnt" }, $"{side}_lowerArm_jnt", $"{side}_hand_jnt",
				new[] { "arm_lower" + l, "lowerarm" + l, L + "forearm" }, new[] { "hand" + l, L + "hand" } );
			yield return new Limb( new[] { $"{side}_upperLeg_jnt", $"{side}_upperLegTop_jnt", $"{side}_upperLegTwist_jnt" }, $"{side}_upperLeg_jnt", $"{side}_lowerLeg_jnt",
				new[] { "leg_upper" + l, "thigh" + l, L + "upleg" }, new[] { "leg_lower" + l, "calf" + l, L + "leg" } );
			yield return new Limb( new[] { $"{side}_lowerLeg_jnt", $"{side}_lowerLegTwist_jnt" }, $"{side}_lowerLeg_jnt", $"{side}_foot_jnt",
				new[] { "leg_lower" + l, "calf" + l, L + "leg" }, new[] { "ankle" + l, "foot" + l, L + "foot" } );
			yield return new Limb( new[] { $"{side}_foot_jnt", $"{side}_ball_jnt" }, $"{side}_foot_jnt", $"{side}_ball_jnt",
				new[] { "ankle" + l, "foot" + l, L + "foot" }, new[] { "ball" + l, L + "toebase" } );
		}
	}

	static GlooShape Brought( GlooShape from, (string Name, int Parent, Transform At)[] bones )
	{
		if ( from is null || bones.Length is 0 or > 255 )
			return null;
		int Its( string[] names ) => names.Select( x => Array.FindIndex( bones, y => y.Name.EndsWith( x, StringComparison.OrdinalIgnoreCase ) && (y.Name.Length == x.Length || !char.IsLetter( y.Name[y.Name.Length - x.Length - 1] )) ) ).FirstOrDefault( x => x >= 0, -1 );
		int Own( string name ) => Array.FindIndex( from.Bones, x => x.Equals( name, StringComparison.OrdinalIgnoreCase ) );

		// Along the limb, and forward as nearly as that goes
		static Transform Frame( Vector3 at, Vector3 to )
		{
			var along = (to - at).Normal;
			var ahead = MathF.Abs( along.x ) > 0.8f ? Vector3.Up : Vector3.Forward;
			return new Transform( at, Rotation.LookAt( along, (ahead - along * ahead.Dot( along )).Normal ) );
		}

		var moves = new (int Bone, Transform From, Transform To, float Long, float Wide)?[from.Bones.Length];
		int found = 0;
		foreach ( var limb in Limbs() )
		{
			int a = Own( limb.From ), b = Own( limb.To ), c = Its( limb.Its ), d = Its( limb.ItsEnd );
			if ( a < 0 || b < 0 || c < 0 || d < 0 )
				continue;
			Vector3 A = from.Bind[a].Position, B = from.Bind[b].Position, C = bones[c].At.Position, D = bones[d].At.Position;
			if ( A.Distance( B ) < 0.5f || C.Distance( D ) < 0.5f )
				continue;
			found++;
			float longer = C.Distance( D ) / A.Distance( B );
			foreach ( var name in limb.Bones )
			{
				if ( Own( name ) is >= 0 and var bone )
					moves[bone] = (c, Frame( A, B ), Frame( C, D ), Math.Clamp( longer, 0.5f, 1.8f ), Math.Clamp( longer, 0.85f, 1.25f ));
			}
		}
		// Not one with arms and legs like these
		if ( found < 8 )
			return null;

		var vertices = from.Vertices.AsSpan().ToArray();
		var kept = new bool[vertices.Length];
		for ( int i = 0; i < vertices.Length; i++ )
		{
			ref var vertex = ref vertices[i];
			Vector3 at = default, normal = default, tangent = default;
			float all = 0;
			var own = new (byte Bone, byte Weight)[] { (vertex.Bones.r, vertex.Weights.r), (vertex.Bones.g, vertex.Weights.g), (vertex.Bones.b, vertex.Weights.b), (vertex.Bones.a, vertex.Weights.a) };
			var next = new Dictionary<int, int>();
			foreach ( var (bone, weight) in own )
			{
				if ( weight == 0 || moves[bone] is not { } move )
					continue;
				var local = move.From.PointToLocal( vertex.Position );
				at += move.To.PointToWorld( new Vector3( local.x * move.Long, local.y * move.Wide, local.z * move.Wide ) ) * weight;
				var turn = move.To.Rotation * move.From.Rotation.Inverse;
				normal += turn * vertex.Normal * weight;
				tangent += turn * new Vector3( vertex.Tangent.x, vertex.Tangent.y, vertex.Tangent.z ) * weight;
				next[move.Bone] = next.GetValueOrDefault( move.Bone ) + weight;
				all += weight;
			}
			if ( all <= 0 )
				continue;
			kept[i] = true;
			(vertex.Position, vertex.Normal, vertex.Tangent) = (at / all, normal.Normal, new Vector4( tangent.Normal, vertex.Tangent.w ));
			var order = next.OrderByDescending( x => x.Value ).Concat( Enumerable.Repeat( new KeyValuePair<int, int>( 0, 0 ), 4 ) ).Take( 4 ).ToArray();
			vertex.Bones = new Color32( (byte)order[0].Key, (byte)order[1].Key, (byte)order[2].Key, (byte)order[3].Key );
			byte Part( int x ) => (byte)(order[x].Value * 255 / all);
			byte second = Part( 1 ), third = Part( 2 ), fourth = Part( 3 );
			vertex.Weights = new Color32( (byte)(255 - second - third - fourth), second, third, fourth );
		}
		var indices = new List<int>();
		for ( int i = 0; i + 2 < from.Indices.Length; i += 3 )
		{
			if ( kept[from.Indices[i]] && kept[from.Indices[i + 1]] && kept[from.Indices[i + 2]] )
				indices.AddRange( new[] { from.Indices[i], from.Indices[i + 1], from.Indices[i + 2] } );
		}
		var shape = new GlooShape { Name = from.Name, Bones = bones.Select( x => x.Name ).ToArray(), Parents = bones.Select( x => x.Parent ).ToArray(), Bind = bones.Select( x => x.At.WithScale( 1 ) ).ToArray(), Vertices = vertices, Indices = indices.ToArray() };
		shape.Finish();
		return shape;
	}
}

/// <summary>
/// The foam that somebody has on them: it swells up around them where they're hit with it, until there's nothing else to be
/// seen of them, and then it bursts or crumbles off. Every machine has its own.
/// </summary>
[Hide]
public sealed class GlooSkin : Component
{
	const float Swells = 0.3f, Stays = 5, Crumbles = 1.1f;

	BaseNpc on;
	SkinnedModelRenderer body, shown;
	GlooShape shape;
	/// <summary>The one it had before, for a moment longer.</summary>
	GameObject last;
	TimeSince sinceShown = 1;
	TyphonModel.Vertex[] vertices;
	float[] amount, wanted, roughness, bulges;
	bool changing, held, broken, asked;
	TimeSince added;
	readonly List<Vector3> early = new();

	/// <summary>How much of them it covers, from 0 to 1.</summary>
	internal float Covers { get; private set; }

	/// <summary>Whether it's one that foam can be on, once that's known.</summary>
	internal bool Fits => shape is not null;

	/// <summary>Adds some where they've been hit.</summary>
	internal static void Add( BaseNpc npc, Vector3 at )
	{
		if ( npc.Health <= 0 || !Renderer( npc ).IsValid() )
			return;
		var skin = npc.GetComponent<GlooSkin>();
		if ( !skin.IsValid() )
		{
			skin = OwnPart.AddTo<GlooSkin>( npc.GameObject );
			skin.on = npc;
		}
		skin.Hit( at );
	}

	static SkinnedModelRenderer Renderer( BaseNpc npc ) => npc switch
	{
		Typhon typhon => typhon.Renderer,
		Person person => person.Renderer,
		Robot robot => robot.Renderer,
		_ => npc.GetComponentsInChildren<SkinnedModelRenderer>().Where( x => !x.BoneMergeTarget.IsValid() ).MaxBy( x => x.Model?.BoneCount ?? 0 ),
	};

	bool Holds => on switch { Typhon typhon => typhon.Stuck, Person person => person.Stuck, Robot robot => robot.Stunned && held, _ => GlooCoat.Has( on ) };

	void Hit( Vector3 at )
	{
		added = 0;
		if ( shape is null )
		{
			early.Add( at );
			if ( !asked )
			{
				asked = true;
				_ = Make();
			}
			return;
		}
		Swell( at );
	}

	async Task Make()
	{
		body = Renderer( on );
		if ( PreyGameMount.Current is not { } host || !body.IsValid() || await GlooShape.For( host, on, body.Model ) is not { } made || !IsValid || !body.IsValid() )
			return;
		shape = made;
		vertices = shape.Vertices.AsSpan().ToArray();
		(amount, wanted) = (new float[vertices.Length], new float[vertices.Length]);
		// Neighbours that are in the same place have to go together
		roughness = Array.ConvertAll( vertices, x => 0.84f + 0.16f * MathF.Sin( x.Position.x * 0.9f + 1 ) * MathF.Sin( x.Position.y * 1.1f ) * MathF.Sin( x.Position.z * 0.8f + 2 ) );

		bulges = Array.ConvertAll( vertices, x => 1 + 0.75f * MathF.Sin( x.Position.x * 0.55f ) * MathF.Sin( x.Position.y * 0.6f + 1 ) * MathF.Sin( x.Position.z * 0.5f + 2 ) );

		foreach ( var at in early )
			Swell( at );
		early.Clear();
	}

	void Swell( Vector3 at )
	{
		if ( broken || held || !body.IsValid() )
			return;
		// To where that would be on them if they stood still
		var there = body.WorldTransform.PointToLocal( at );
		if ( body.GetClosestBone( at ) is { } bone && body.TryGetBoneTransform( bone.Name, out var place ) && Array.FindIndex( shape.Bones, x => x.Equals( bone.Name, StringComparison.OrdinalIgnoreCase ) ) is >= 0 and var index )
			there = shape.Bind[index].ToWorld( place.WithScale( 1 ).ToLocal( new Transform( at ) ) ).Position;
		// What hits the air beside them is on them all the same
		var nearest = shape.Vertices[0].Position;
		foreach ( var vertex in shape.Vertices )
		{
			if ( vertex.Position.DistanceSquared( there ) < nearest.DistanceSquared( there ) )
				nearest = vertex.Position;
		}
		float reach = MathF.Max( shape.Bounds.Size.Length * 0.17f, 9 );
		float total = 0;
		for ( int i = 0; i < wanted.Length; i++ )
		{
			float far = shape.Vertices[i].Position.Distance( nearest ) / reach;
			if ( far < 1 )
				wanted[i] = MathF.Min( wanted[i] + 0.95f * (1 - far * far) * roughness[i] + 0.05f, 1 );
			total += wanted[i];
		}
		Covers = total / wanted.Length;
		changing = true;
	}

	/// <summary>
	/// Nothing about a model can be changed once it has been shown, so as it grows there's a new one every so often. The one before
	/// stays until that's there, or they'd be bare for a moment.
	/// </summary>
	void Show()
	{
		sinceShown = 0;
		if ( last.IsValid() )
			last.Destroy();
		last = shown.IsValid() ? shown.GameObject : null;
		shown = null;
		var indices = new List<int>( shape.Indices.Length );
		for ( int i = 0; i + 2 < shape.Indices.Length; i += 3 )
		{
			int a = shape.Indices[i], b = shape.Indices[i + 1], c = shape.Indices[i + 2];
			if ( amount[a] > 0.02f || amount[b] > 0.02f || amount[c] > 0.02f )
			{
				indices.Add( a );
				indices.Add( b );
				indices.Add( c );
			}
		}
		if ( indices.Count == 0 )
			return;
		Place();
		var mesh = new Mesh( shape.Material, MeshPrimitiveType.Triangles );
		mesh.CreateVertexBuffer( vertices.Length, vertices.AsSpan() );
		mesh.CreateIndexBuffer( indices.Count, indices );
		mesh.Bounds = shape.Bounds;
		var builder = Model.Builder.WithName( $"prey_gloo_{Guid.NewGuid():n}" );
		for ( int i = 0; i < shape.Bones.Length; i++ )
			builder.AddBone( shape.Bones[i], shape.Bind[i].Position, shape.Bind[i].Rotation, shape.Parents[i] < 0 ? null : shape.Bones[shape.Parents[i]] );
		builder.AddMesh( mesh );
		builder.WithViewBounds( shape.Bounds.Grow( shape.Bounds.Size.Length * 0.35f ) );
		var go = new GameObject( body.GameObject, false, "GLOO" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		shown = go.AddComponent<SkinnedModelRenderer>();
		shown.Model = builder.Create();
		shown.BoneMergeTarget = body;
		go.Enabled = true;
	}

	void Place()
	{
		float lumps = Math.Clamp( shape.Bounds.Size.Length * 0.016f, 0.8f, 3 );
		for ( int i = 0; i < vertices.Length; i++ )
		{
			// Any of it is thicker than they are, and what there's none of is well inside
			float much = amount[i] <= 0.02f ? 0 : 0.5f + 0.5f * amount[i];
			vertices[i].Position = Vector3.Lerp( shape.Roots[i], shape.Vertices[i].Position + shape.Vertices[i].Normal * lumps * bulges[i], much );
		}
	}

	protected override void OnUpdate()
	{
		if ( !on.IsValid() || on.Health <= 0 )
		{
			if ( !broken && Covers > 0 )
				Break();
			Destroy();
			return;
		}
		if ( shape is null )
		{
			if ( added > 10 )
				Destroy();
			return;
		}
		if ( broken )
			return;

		if ( !held && on is Robot { Stunned: true } && Covers > 0 && added < 1 )
			held = true;
		bool holds = Holds;
		if ( holds && (!held || Covers < 1) )
		{
			// All of them, now
			held = true;
			Array.Fill( wanted, 1 );
			Covers = 1;
			changing = true;
		}
		if ( held && !holds )
		{
			Break();
			Destroy();
			return;
		}
		if ( !held && added > Stays && Covers > 0 )
		{
			Array.Clear( wanted );
			Covers = 0;
			changing = true;
		}
		if ( Networking.IsHost == false )
			GlooCoat.Weigh( on, Covers * 0.8f );
		if ( last.IsValid() && sinceShown > 0.04f )
			last.Destroy();
		if ( !changing )
			return;

		changing = false;
		float grows = Time.Delta / Swells, goes = Time.Delta / Crumbles, most = 0;
		for ( int i = 0; i < amount.Length; i++ )
		{
			amount[i] = amount[i] < wanted[i] ? MathF.Min( amount[i] + grows, wanted[i] ) : MathF.Max( amount[i] - goes, wanted[i] );
			changing |= amount[i] != wanted[i];
			most = MathF.Max( most, amount[i] );
		}
		if ( sinceShown > 0.07f || !changing )
			Show();
		if ( most <= 0 )
			Destroy();
	}

	/// <summary>All of it flies off them.</summary>
	void Break()
	{
		broken = true;
		if ( shape is null || !body.IsValid() )
			return;
		var shards = PreyGameMount.Current?.Station?.GetShards();
		float size = shape.Bounds.Size.Length;
		int count = Math.Clamp( (int)(size / 24), 1, 5 );
		for ( int i = 0; i < count; i++ )
		{
			// Here and there on them, wherever there's some
			int vertex = Game.Random.Int( 0, amount.Length - 1 );
			for ( int tries = 0; tries < 20 && amount[vertex] < 0.4f; tries++ )
				vertex = Game.Random.Int( 0, amount.Length - 1 );
			if ( amount[vertex] < 0.1f )
				continue;
			var at = body.TryGetBoneTransform( shape.Bones[shape.Vertices[vertex].Bones.r], out var bone )
				? bone.WithScale( 1 ).PointToWorld( shape.Bind[shape.Vertices[vertex].Bones.r].PointToLocal( vertices[vertex].Position ) ) : body.WorldTransform.PointToWorld( vertices[vertex].Position );
			StationShard.Scatter( Scene, at, Math.Clamp( size * 0.14f, 7, 26 ), (at - body.WorldPosition).WithZ( 0 ).Normal, i < 3 ? shards : null );
		}
	}

	protected override void OnDestroy()
	{
		if ( shown.IsValid() )
			shown.GameObject.Destroy();
		if ( last.IsValid() )
			last.Destroy();
		if ( on.IsValid() && !Networking.IsHost )
			GlooCoat.Weigh( on, 0 );
	}
}

/// <summary>How much foam somebody has on them, and what that does to them. With enough they can't move for a while. Host only.</summary>
[Hide]
public sealed class GlooCoat : Component
{
	const float Dries = 5, Holds = 8, Slows = 0.6f;
	int count;
	TimeUntil gone, holds;
	BaseNpc npc;
	NavigationLayer walks;
	FlyingLayer flies;
	(float Walk, float Run) speeds;

	/// <summary>Somebody else's is held by this and nothing more.</summary>
	[Property, Hide] bool Held { get; set; }

	internal static bool Has( BaseNpc npc ) => npc.GetComponent<GlooCoat>() is { Held: true };

	internal static void Cover( BaseNpc npc )
	{
		if ( npc.Health <= 0 )
			return;
		var coat = npc.GetComponent<GlooCoat>();
		if ( !coat.IsValid() )
		{
			coat = OwnPart.AddTo<GlooCoat>( npc.GameObject );
			coat.Begin( npc );
		}
		coat.Add();
	}

	void Begin( BaseNpc npc )
	{
		this.npc = npc;
		walks = npc.GetComponent<NavigationLayer>();
		flies = npc.GetComponent<FlyingLayer>();
		speeds = flies.IsValid() ? (flies.WalkSpeed, flies.RunSpeed) : walks.IsValid() ? (walks.WalkSpeed, walks.RunSpeed) : default;
	}

	/// <summary>The larger they are the more it takes: three for a Mimic, ten for a Phantom.</summary>
	int Needs => Math.Clamp( (int)MathF.Round( npc.EyeHeight / Space.Metre * 5.5f ), 3, 18 );

	/// <summary>Everything they do is that much slower.</summary>
	internal static void Weigh( BaseNpc npc, float much )
	{
		if ( npc is Typhon typhon )
			typhon.Burden = much;
		else if ( npc is Person person )
			person.Burden = much;
	}

	void Slow( float much )
	{
		Weigh( npc, much );
		float left = Held ? 0.001f : 1 - Slows * much;
		if ( flies.IsValid() )
			(flies.WalkSpeed, flies.RunSpeed) = (speeds.Walk * left, speeds.Run * left);
		else if ( walks.IsValid() )
			(walks.WalkSpeed, walks.RunSpeed) = (speeds.Walk * left, speeds.Run * left);
	}

	void Add()
	{
		if ( !holds )
			return;
		count++;
		gone = Dries;
		if ( count < Needs )
		{
			Slow( (float)count / Needs );
			return;
		}
		count = 0;
		holds = Holds;
		switch ( npc )
		{
			case Typhon typhon: typhon.Stick( Holds ); break;
			case Person person: person.Stick( Holds ); break;
			case Robot robot: robot.Stun( Holds ); break;
			default:
				Held = true;
				walks?.Stop();
				break;
		}
		Slow( Held ? 1 : 0 );
	}

	protected override void OnUpdate()
	{
		if ( !npc.IsValid() || npc.Health <= 0 )
		{
			Destroy();
			return;
		}
		if ( holds && (gone || count == 0) )
			Destroy();
	}

	protected override void OnDestroy()
	{
		if ( !npc.IsValid() )
			return;
		Held = false;
		Slow( 0 );
	}
}
