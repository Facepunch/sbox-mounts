namespace Marathon.Formats;

/// <summary>
/// An enemy's animation rig (tag class 0x8080BADB): which slot of a clip drives each bone, and what
/// the slot's values are measured against. See docs/enemies.md.
///
/// Legs, spine and arms are stored in body space, so one clip plants the feet and holds a gun
/// properly on differently built robots; the rest are changes from the rest pose. The rig is a list
/// of named pieces (the shared robot body, then each robot's own armour), and a clip only drives
/// the pieces it names.
/// </summary>
public sealed class EnemyRig
{
	const uint RigListClass = 0x8080AE7F;
	const int RecordSize = 0x48;

	enum Turn { Rest, Local, Body }
	enum Place { Rest, Local, FromParent, RestInBody, FromBone }

	public TigerSkeleton Skeleton { get; private set; }
	public int Count { get; private set; }

	int[] slot, from;
	Turn[] turn;
	Place[] place;
	(uint Rig, int Slots)[] pieces;
	readonly Dictionary<TigerClip, int[]> maps = [];

	public int Chest { get; private set; } = -1;
	public int Head { get; private set; } = -1;
	public int Pelvis { get; private set; } = -1;
	public int RightHand { get; private set; } = -1;
	public int LeftHand { get; private set; } = -1;

	/// <summary>The bone a gun sits on.</summary>
	public int Grip { get; private set; } = -1;

	// Bone names every humanoid in the game shares.
	const uint PelvisName = 0x6EBAC0C7, ChestName = 0xA2A652A3, HeadName = 0x40D6927E, RightWristName = 0xEA6B9DDE, LeftWristName = 0x67CB838C, GripName = 0xEF4BAB19;

	public static EnemyRig Read( byte[] d, TigerSkeleton skeleton )
	{
		if ( d is null || d.Length < 0x400 || skeleton is null ) return null;
		int at = -1;
		for ( int o = 0x288; o < 0x600 && o + 4 <= d.Length; o += 4 )
			if ( BitConverter.ToUInt32( d, o ) == RigListClass ) { at = o; break; }
		if ( at < 0 ) return null;
		int shift = at - 0x288; // some rigs start with a longer header; everything after it moves along

		int Data( int field ) => (int)(field + 8 + BitConverter.ToInt64( d, field + 8 )) + 16;
		int n = (int)BitConverter.ToInt64( d, 0x218 + shift );
		int slots = Data( 0x218 + shift ), records = Data( 0x1E0 + shift );
		if ( n != skeleton.Count || slots + n * 2 > d.Length || records + n * RecordSize > d.Length ) return null;

		var rig = new EnemyRig { Skeleton = skeleton, Count = n, slot = new int[n], from = new int[n], turn = new Turn[n], place = new Place[n] };
		int list = (int)BitConverter.ToInt64( d, at - 8 );
		rig.pieces = new (uint, int)[list];
		for ( int i = 0; i < list; i++ )
			rig.pieces[i] = (BitConverter.ToUInt32( d, at + 8 + i * 8 ), BitConverter.ToUInt16( d, at + 12 + i * 8 ));

		for ( int b = 0; b < n; b++ )
		{
			int s = rig.slot[b] = BitConverter.ToUInt16( d, slots + b * 2 );
			int r = records + s * RecordSize;
			int turnKind = BitConverter.ToUInt16( d, r + 8 ), placeKind = BitConverter.ToUInt16( d, r + 28 );
			rig.from[b] = BitConverter.ToUInt16( d, r + 30 );
			bool limb = BitConverter.ToUInt16( d, r + 46 ) != 0xFFFF;

			rig.turn[b] = turnKind switch { 2 or 6 => Turn.Body, 1 => Turn.Rest, _ => Turn.Local };
			// Hands and feet are also stored as targets for a limb solver; the limb's own turns give
			// the same place, so they aren't needed.
			rig.place[b] = rig.turn[b] switch
			{
				Turn.Rest => Place.Rest,
				Turn.Local => turnKind == 4 ? Place.FromBone : Place.Local,
				_ when placeKind == 4 => Place.RestInBody,
				_ when skeleton.Parent[b] == 0 => Place.FromBone,
				_ when placeKind == 3 && limb => Place.FromBone,
				_ => Place.FromParent,
			};
			if ( turnKind == 4 ) rig.from[b] = 0;

			switch ( skeleton.NameHash[b] )
			{
				case PelvisName: rig.Pelvis = b; break;
				case ChestName: rig.Chest = b; break;
				case HeadName: rig.Head = b; break;
				case RightWristName: rig.RightHand = b; break;
				case LeftWristName: rig.LeftHand = b; break;
				case GripName: rig.Grip = b; break;
			}
		}
		return rig;
	}

	/// <summary>The clip's slot for each of this rig's bones, or -1.</summary>
	int[] Map( TigerClip clip )
	{
		lock ( maps )
		{
			if ( maps.TryGetValue( clip, out var known ) ) return known;
			var map = new int[Count];
			for ( int b = 0; b < Count; b++ )
			{
				map[b] = -1;
				int start = 0;
				foreach ( var piece in pieces )
				{
					if ( slot[b] < start + piece.Slots )
					{
						int other = 0;
						foreach ( var theirs in clip.Rigs )
						{
							if ( theirs.Rig == piece.Rig && theirs.Slots == piece.Slots ) { map[b] = other + slot[b] - start; break; }
							other += theirs.Slots;
						}
						break;
					}
					start += piece.Slots;
				}
			}
			return maps[clip] = map;
		}
	}

	/// <summary>A pose as the clips store it: every bone's values in the rig's own terms.</summary>
	public sealed class Pose( EnemyRig rig )
	{
		internal readonly bool[] On = new bool[rig.Count];
		internal readonly Rotation[] Rot = new Rotation[rig.Count];
		internal readonly Vector3[] Pos = new Vector3[rig.Count];
		internal readonly float[] Size = new float[rig.Count];

		public void CopyFrom( Pose other )
		{
			Array.Copy( other.On, On, On.Length );
			Array.Copy( other.Rot, Rot, Rot.Length );
			Array.Copy( other.Pos, Pos, Pos.Length );
			Array.Copy( other.Size, Size, Size.Length );
		}

		/// <summary>Moves this pose towards another.</summary>
		public void Blend( Pose to, float amount )
		{
			if ( amount <= 0 ) return;
			for ( int b = 0; b < On.Length; b++ )
			{
				if ( !to.On[b] ) continue;
				if ( !On[b] || amount >= 1 ) { On[b] = true; Rot[b] = to.Rot[b]; Pos[b] = to.Pos[b]; Size[b] = to.Size[b]; continue; }
				Rot[b] = Rotation.Slerp( Rot[b], to.Rot[b], amount );
				Pos[b] = Vector3.Lerp( Pos[b], to.Pos[b], amount );
				Size[b] = MathX.Lerp( Size[b], to.Size[b], amount );
			}
		}

		/// <summary>Lays a clip of changes (recoil, an aim grid) over this pose.</summary>
		public void Add( Pose change, float amount )
		{
			for ( int b = 0; b < On.Length; b++ )
			{
				if ( !change.On[b] ) continue;
				if ( !On[b] )
				{
					// Something this pose leaves at rest (a launcher folded on the back): changed from there.
					if ( rig.turn[b] != Turn.Rest || rig.place[b] != Place.Rest ) continue;
					(On[b], Rot[b], Pos[b], Size[b]) = (true, Rotation.Identity, Vector3.Zero, 1);
				}
				Rot[b] *= Rotation.Slerp( Rotation.Identity, change.Rot[b], amount );
				Pos[b] += change.Pos[b] * amount;
			}
		}
	}

	public Pose NewPose() => new( this );

	public void Sample( TigerClip clip, float frame, Pose pose )
	{
		var map = Map( clip );
		for ( int b = 0; b < Count; b++ )
		{
			int s = map[b];
			pose.On[b] = s >= 0 && clip.HasRotation( s );
			if ( !pose.On[b] ) { pose.Rot[b] = Rotation.Identity; pose.Pos[b] = Vector3.Zero; pose.Size[b] = 1; continue; }
			pose.Rot[b] = clip.RotationAt( s, frame );
			pose.Pos[b] = clip.PositionAt( s, frame );
			pose.Size[b] = clip.ScaleAt( s, frame );
		}
	}

	/// <summary>Whether a clip holds changes to a pose instead of a pose: nothing in it puts the hips anywhere.</summary>
	public bool IsChange( TigerClip clip )
	{
		if ( Pelvis < 0 )
		{
			// No hips to go by: a pose has its parts somewhere, a change barely moves them.
			var map = Map( clip );
			for ( int b = 1; b < Count; b++ )
				if ( map[b] >= 0 && clip.HasPosition( map[b] ) && place[b] != Place.Rest && clip.PositionAt( map[b], 0 ).Length > 0.35f ) return false;
			return true;
		}
		int s = Map( clip )[Pelvis];
		return s < 0 || !clip.HasRotation( s ) || clip.RotationAt( s, 0 ).Angle() < 3f;
	}

	/// <summary>Where a pose puts every bone, in metres in body space.</summary>
	public void Solve( Pose pose, Rotation[] rot, Vector3[] pos )
	{
		var s = Skeleton;
		for ( int b = 0; b < Count; b++ )
		{
			int p = s.Parent[b];
			if ( p < 0 || p >= b ) { rot[b] = Rotation.Identity; pos[b] = Vector3.Zero; continue; }
			var follow = pos[p] + rot[p] * s.LocalPosition[b];
			if ( !pose.On[b] ) { rot[b] = rot[p] * s.LocalRotation[b]; pos[b] = follow; continue; }

			rot[b] = turn[b] switch
			{
				Turn.Body => pose.Rot[b],
				Turn.Local => rot[p] * pose.Rot[b],
				_ => rot[p] * s.LocalRotation[b] * pose.Rot[b],
			};
			switch ( place[b] )
			{
				case Place.Rest: pos[b] = pos[p] + rot[p] * (s.LocalPosition[b] + s.LocalRotation[b] * pose.Pos[b]); break; // moved in its own axes
				case Place.Local: pos[b] = pos[p] + rot[p] * pose.Pos[b]; break;
				case Place.RestInBody: pos[b] = s.ModelPosition[b] + pose.Pos[b]; break;
				case Place.FromBone:
					// Kept to this robot's own build: only the direction comes from the clip.
					int f = from[b];
					float reach = f == 0 ? 0 : (s.ModelPosition[b] - s.ModelPosition[f]).Length;
					pos[b] = f < b ? pos[f] + (reach > 0.01f ? pose.Pos[b].Normal * reach : pose.Pos[b]) : follow;
					break;
				default: pos[b] = follow; break;
			}
			// A spine bone between two driven ones takes the middle.
			if ( p > 0 && !pose.On[p] && s.Parent[p] > 0 && place[b] == Place.FromBone && s.Parent[p] == from[b] )
			{
				var carried = rot[b] * s.LocalRotation[b].Inverse;
				rot[p] = Rotation.Slerp( rot[p], carried, 0.5f );
			}
		}
	}

	/// <summary>
	/// How fast a walk covers ground, in metres a second: the clips run on the spot, so whichever
	/// foot is lowest slides back at the speed the body should move forward.
	/// </summary>
	public float Stride( TigerClip clip )
	{
		var pose = NewPose();
		var rot = new Rotation[Count]; var pos = new Vector3[Count]; var last = new Vector3[Count];
		var speeds = new List<float>();
		float feet = (Pelvis > 0 ? Skeleton.ModelPosition[Pelvis].z : Skeleton.ModelPosition.Max( x => x.z )) * 0.4f;
		for ( int f = 0; f < clip.Frames; f++ )
		{
			Sample( clip, f, pose );
			Solve( pose, rot, pos );
			int low = -1;
			for ( int b = 1; b < Count; b++ )
				if ( pose.On[b] && Skeleton.ModelPosition[b].z < feet && Skeleton.Parent[b] > 0 && (low < 0 || pos[b].z < pos[low].z) ) low = b;
			if ( f > 0 && low >= 0 ) speeds.Add( (pos[low] - last[low]).WithZ( 0 ).Length * TigerClip.FramesPerSecond );
			pos.CopyTo( last, 0 );
		}
		if ( speeds.Count == 0 ) return 1f;
		speeds.Sort();
		return speeds[speeds.Count / 2];
	}

	/// <summary>Re-seats everything hanging off a bone after the bone itself was moved.</summary>
	public void Reseat( int bone, Rotation[] localRot, Vector3[] localPos, Rotation[] rot, Vector3[] pos )
	{
		var s = Skeleton;
		for ( int b = bone + 1; b < Count; b++ )
		{
			int p = s.Parent[b];
			bool below = false;
			for ( int a = p; a >= bone; a = s.Parent[a] ) if ( a == bone ) { below = true; break; }
			if ( !below ) continue;
			rot[b] = rot[p] * localRot[b];
			pos[b] = pos[p] + rot[p] * localPos[b];
		}
	}
}
