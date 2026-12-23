using Marathon.Formats;

namespace Marathon.Game;

/// <summary>
/// Plays Marathon's own first-person clips: where the gun sits against the camera, where the arms
/// and fingers are, and how the camera moves, plus the matching clip on the gun's own parts.
/// Nothing is authored here.
///
/// Fire and reload clips belong to one kind of gun and are played as they are. The idle, ready,
/// sprint, jump and land clips are shared by every long gun (or every pistol) and are authored
/// around one gun's hold, so for any other gun they are played as movement away from that shared
/// hold, applied to the gun's own. A gun's own hold is the pose its fire clip settles in.
///
/// Jumping, landing, walking and crouching are clips of movement alone (see
/// <see cref="ArmRig.IsAdditive"/>), added on top of whatever else is playing.
/// </summary>
internal sealed class ViewModelAnimator
{
	const float Scale = 39.37f;
	const int CameraSlot = 1, GunSlot = 3, OtherHandSlot = 4;

	/// <summary>The clips all long guns share, and the ones all pistols share.</summary>
	sealed record SharedClips( uint Idle, uint AdsIdle, uint Ready, uint SprintEnter, uint SprintLoop, uint SprintExit )
	{
		/// <summary>Movement clips at the hip, aiming and sprinting.</summary>
		public (uint Hip, uint Ads, uint Sprint) Jump { get; init; }
		public (uint Hip, uint Ads, uint Sprint) LandSoft { get; init; }
		public (uint Hip, uint Ads, uint Sprint) LandHard { get; init; }
		public uint Walk { get; init; }
		public uint Crouch { get; init; }
		public uint AdsCrouch { get; init; }
	}
	static readonly SharedClips LongGun = new( 0x80A76C2E, 0x80A76A21, 0x80A76B8E, 0x80A76B31, 0x80A76AC0, 0x80A76BFA )
	{
		Jump = (0x80A76BC9, 0x80A76A6C, 0x80A76B5C),
		LandSoft = (0x80A76B27, 0x80A76AFE, 0x80A76B14),
		LandHard = (0x80A76B3D, 0x80A76BD9, 0x80A76BD4),
		Walk = 0x80A76A9F,
		Crouch = 0x80A76A77,
		AdsCrouch = 0x80A76BA8,
	};
	static readonly SharedClips Pistol = new( 0x80A768F6, 0x80A7685E, 0x80A76892, 0x80A76844, 0x80A76899, 0x80A768F7 )
	{
		Jump = (0x80A768E9, 0x80A768B0, 0x80A76852),
		LandSoft = (0x80A768C1, 0x80A7689D, 0x80A768EC),
		LandHard = (0x80A768C0, 0x80A76885, 0x80A76903),
		Walk = 0x80A768AD,
		Crouch = 0x80A768D9,
		AdsCrouch = 0x80A76841,
	};

	readonly GunRecord record;
	readonly SharedClips shared;
	TigerSkeleton body;
	string[] boneNames;

	enum State { Idle, Ready, Fire, Reload, ReloadEnter, ReloadLoop, ReloadExit, SprintEnter, Sprint, SprintExit }

	State state;
	uint clipTag, gunTag;
	TigerClip clip;
	float frame, speed = 1f;
	bool loop;
	/// <summary>Set for a shared clip: it moves the gun's own hold instead of placing it.</summary>
	bool relative;

	/// <summary>The pose before movement is added, which the next clip blends from.</summary>
	readonly Transform[] basePose = new Transform[ArmRig.SlotCount];
	readonly Transform[] pose = new Transform[ArmRig.SlotCount], from = new Transform[ArmRig.SlotCount], raw = new Transform[ArmRig.SlotCount];
	readonly Transform[] hip = new Transform[ArmRig.SlotCount], ads = new Transform[ArmRig.SlotCount];
	readonly Transform[] sharedHip = new Transform[ArmRig.SlotCount], sharedAds = new Transform[ArmRig.SlotCount];
	Transform[] bones;
	float blend = 1f, blendTime = 0.12f;
	bool hasPose, prepared;

	/// <summary>How strongly each wrist is held to each mounting point now, and when this clip began.</summary>
	readonly Dictionary<(int Slot, uint Marker), (float Weight, Transform Place)> pins = new(), pinsFrom = new();

	/// <summary>Called with each sound cue as the clip passes it.</summary>
	public Action<uint> OnCue { get; set; }
	(int Frame, uint Cue)[] cues = [];
	int nextCue;

	void RunCues( float upTo )
	{
		while ( nextCue < cues.Length && cues[nextCue].Frame <= upTo ) OnCue?.Invoke( cues[nextCue++].Cue );
	}

	public string Status => $"{state} {clipTag:x8} {frame:0.0}/{clip?.Frames ?? 0}";
	public bool Aiming { get; private set; }

	/// <summary>The gun against the camera, in inches.</summary>
	public Transform Gun => new( pose[GunSlot].Position * Scale, pose[GunSlot].Rotation );

	/// <summary>How the clip moves the camera from its resting place.</summary>
	public Rotation CameraTurn => hasPose ? pose[CameraSlot].Rotation : Rotation.Identity;

	/// <summary>The gun's settled aiming position against the camera, in inches.</summary>
	public Transform AimedGun => new( ads[GunSlot].Position * Scale, ads[GunSlot].Rotation );

	public ViewModelAnimator( GunRecord record )
	{
		this.record = record;
		shared = record.Pistol ? Pistol : LongGun;
	}

	static TigerClip Clip( uint tag ) => MarathonMount.Current?.Clip( tag );

	bool Prepare()
	{
		if ( prepared ) return body is not null;
		var mount = MarathonMount.Current;
		if ( mount is null ) return false;
		prepared = true;
		body = TigerSkeleton.Read( mount.ReadTag( MarathonMount.RunnerRig ) );
		if ( body is null || Clip( shared.Idle ) is not { } idle || Clip( shared.AdsIdle ) is not { } adsIdle ) { body = null; return false; }
		boneNames = Enumerable.Range( 0, body.Count ).Select( i => BodyModelLoader.BoneName( body, i ) ).ToArray();
		bones = new Transform[body.Count];

		ArmRig.Read( idle, 0, sharedHip );
		ArmRig.Read( adsIdle, 0, sharedAds );
		if ( Clip( record.Arms.Fire ) is { } fire ) ArmRig.Read( fire, fire.Frames - 1, hip );
		else sharedHip.CopyTo( hip, 0 );

		if ( Clip( record.Arms.AdsFire ) is { } adsFire ) ArmRig.Read( adsFire, adsFire.Frames - 1, ads );
		else
		{
			// No aimed fire clip: the gun goes to the shared aiming spot in the hands that hold it at the hip.
			hip.CopyTo( ads, 0 );
			for ( int i = 5; i <= 8; i++ ) ads[i] = sharedAds[i];
			ads[GunSlot] = sharedAds[GunSlot];
			ads[OtherHandSlot] = sharedAds[GunSlot].ToWorld( hip[GunSlot].ToLocal( hip[OtherHandSlot] ) );
		}
		return true;
	}

	void Play( State next, uint tag, uint gun, bool looping, float duration = 0, float blendIn = 0.12f, bool isShared = false )
	{
		state = next;
		clipTag = tag; gunTag = gun; loop = looping; relative = isShared; frame = 0;
		clip = Clip( tag );
		cues = MarathonMount.Current?.Cues( tag ) ?? [];
		nextCue = 0;
		speed = duration > 0 && clip is not null ? clip.Duration / duration : 1f;
		blendTime = blendIn;
		if ( hasPose && blendIn > 0 )
		{
			basePose.CopyTo( from, 0 );
			blend = 0;
			pinsFrom.Clear();
			foreach ( var (k, v) in pins ) pinsFrom[k] = v;
		}
		else blend = 1;
	}

	void Idle( float blendIn = 0.15f ) => Play( State.Idle, Aiming ? shared.AdsIdle : shared.Idle, 0, true, 0, blendIn, true );

	public void Ready()
	{
		if ( !Prepare() ) return;
		Aiming = false; hasPose = false;
		Play( State.Ready, shared.Ready, 0, false, record.EquipTime, 0, true );
	}

	public void Fire()
	{
		uint aimed = record.Arms.AdsFire;
		// Without an aimed clip the hip one is played as movement around the aiming hold.
		bool own = !Aiming || aimed != 0;
		Play( State.Fire, Aiming && aimed != 0 ? aimed : record.Arms.Fire, record.Gun.Fire, false, 0, own ? 0.02f : 0.05f, !own );
	}

	/// <summary>Seconds for each round of a round-by-round reload.</summary>
	float roundTime;

	/// <summary>Plays the reload over its duration; a gun loaded round by round gets its enter clip, then one loop per round.</summary>
	public void Reload( bool empty, float duration )
	{
		roundTime = duration;
		if ( record.Arms.Enter != 0 )
			Play( State.ReloadEnter, empty ? record.Arms.EnterEmpty : record.Arms.Enter, empty ? record.Gun.EnterEmpty : record.Gun.Enter, false );
		else
			Play( State.Reload, empty ? record.Arms.ReloadEmpty : record.Arms.ReloadPartial, empty ? record.Gun.ReloadEmpty : record.Gun.ReloadPartial, false, duration, 0.15f );
	}

	public void ReloadEnded()
	{
		if ( state is State.ReloadEnter or State.ReloadLoop ) Play( State.ReloadExit, record.Arms.Exit, record.Gun.Exit, false );
		else if ( state == State.Reload && clip is not null && frame < clip.Frames - 6 ) Idle();
	}

	public void SetAiming( bool aiming )
	{
		if ( Aiming == aiming ) return;
		Aiming = aiming;
		if ( state is State.Idle or State.Fire or State.SprintEnter or State.Sprint or State.SprintExit or State.Ready ) Idle( record.AdsTime );
	}

	public void SetSprinting( bool sprinting )
	{
		if ( sprinting && !Aiming && state is State.Idle ) Play( State.SprintEnter, shared.SprintEnter, 0, false, 0, 0.12f, true );
		else if ( !sprinting && (state is State.SprintEnter or State.Sprint) ) Play( State.SprintExit, shared.SprintExit, 0, false, 0, 0.12f, true );
	}

	/// <summary>A clip of movement on top of the pose.</summary>
	sealed class Layer
	{
		public TigerClip Clip;
		public float Frame, Weight;
		readonly Transform[] move = new Transform[ArmRig.SlotCount];

		public void AddTo( Transform[] pose )
		{
			if ( Clip is null || Weight <= 0 ) return;
			ArmRig.Read( Clip, Frame, move );
			for ( int i = 0; i < pose.Length; i++ )
				pose[i] = new Transform( pose[i].Position + move[i].Position * Weight, pose[i].Rotation * Rotation.Slerp( Rotation.Identity, move[i].Rotation, Weight ) );
		}
	}

	const float LayerBlend = 0.08f;
	readonly Layer walk = new(), crouch = new();
	/// <summary>Jumps and landings: the newest plays in full while older ones fade out.</summary>
	readonly List<Layer> air = new();
	float walking;
	bool crouching;

	bool Sprinting => state is State.SprintEnter or State.Sprint;

	void PlayAir( (uint Hip, uint Ads, uint Sprint) clips )
	{
		if ( !Prepare() || Clip( Aiming ? clips.Ads : Sprinting ? clips.Sprint : clips.Hip ) is not { } c || !ArmRig.IsAdditive( c ) ) return;
		air.Add( new Layer { Clip = c } );
	}

	public void Jumped() => PlayAir( shared.Jump );

	/// <param name="speed">How fast the player was falling, in inches a second.</param>
	public void Landed( float speed ) => PlayAir( speed > HardLanding ? shared.LandHard : shared.LandSoft );

	/// <summary>A fall fast enough to hurt lands hard. Marathon's own threshold hasn't been found.</summary>
	const float HardLanding = 550f;

	/// <param name="walk">0 standing to 1 at walking pace.</param>
	public void SetMovement( float walk, bool crouched )
	{
		walking = walk;
		crouching = crouched;
	}

	void AddMovement( float delta )
	{
		float step = delta / LayerBlend;

		walk.Clip = Clip( shared.Walk );
		float wanted = Sprinting || Aiming ? 0 : walking;
		walk.Weight = Math.Clamp( wanted, walk.Weight - step, walk.Weight + step );
		if ( walk.Clip is { Frames: > 1 } w ) walk.Frame = (walk.Frame + delta * TigerClip.FramesPerSecond) % (w.Frames - 1);
		walk.AddTo( pose );

		// Crouching plays to its last frame and stays there; standing up lets go of it.
		crouch.Weight = Math.Clamp( crouching ? 1 : 0, crouch.Weight - step * 0.4f, 1 );
		if ( crouch.Weight <= 0 || crouch.Clip is null ) { crouch.Clip = Clip( Aiming ? shared.AdsCrouch : shared.Crouch ); crouch.Frame = 0; }
		else crouch.Frame = Math.Min( crouch.Frame + delta * TigerClip.FramesPerSecond, crouch.Clip.Frames - 1 );
		crouch.AddTo( pose );

		for ( int i = air.Count - 1; i >= 0; i-- )
		{
			var a = air[i];
			a.Frame += delta * TigerClip.FramesPerSecond;
			a.Weight = Math.Clamp( a.Weight + (i == air.Count - 1 ? step : -step), 0, 1 );
			if ( a.Frame >= a.Clip.Frames - 1 || (a.Weight <= 0 && i < air.Count - 1) ) air.RemoveAt( i );
		}
		foreach ( var a in air ) a.AddTo( pose );
	}

	/// <summary>Moves on by some time and works out the pose. False when the clips aren't available.</summary>
	public bool Step( float delta )
	{
		if ( !Prepare() ) return false;
		if ( clip is null ) Idle( 0 );
		if ( clip is null ) return false;

		frame += delta * TigerClip.FramesPerSecond * speed;
		float last = Math.Max( clip.Frames - 1, 0 );
		RunCues( frame );
		if ( frame >= last )
		{
			if ( loop ) { frame = last > 0 ? frame % last : 0; if ( last > 0 ) nextCue = 0; }
			else
			{
				switch ( state )
				{
					case State.ReloadEnter or State.ReloadLoop: Play( State.ReloadLoop, record.Arms.Loop, record.Gun.Loop, false, roundTime, 0.05f ); break;
					case State.SprintEnter: Play( State.Sprint, shared.SprintLoop, 0, true, 0, 0.05f, true ); break;
					default: Idle(); break;
				}
			}
			if ( clip is null ) return false;
		}

		ArmRig.Read( clip, frame, raw );
		if ( relative )
		{
			bool aimedClip = clipTag == shared.AdsIdle;
			var reference = state == State.Fire ? hip : aimedClip ? sharedAds : sharedHip;
			var hold = state == State.Fire || aimedClip ? ads : hip;
			for ( int i = 0; i < raw.Length; i++ ) raw[i] = i == CameraSlot ? raw[i] : Move( hold[i], reference[i], raw[i] );
		}

		if ( blend < 1 )
		{
			blend = blendTime > 0 ? Math.Min( 1, blend + delta / blendTime ) : 1;
			float t = blend * blend * (3 - 2 * blend);
			for ( int i = 0; i < pose.Length; i++ )
				pose[i] = new Transform( Vector3.Lerp( from[i].Position, raw[i].Position, t ), Rotation.Slerp( from[i].Rotation, raw[i].Rotation, t ) );
		}
		else raw.CopyTo( pose, 0 );
		UpdatePins();
		pose.CopyTo( basePose, 0 );
		AddMovement( delta );
		hasPose = true;
		return true;
	}

	void UpdatePins()
	{
		pins.Clear();
		foreach ( var p in clip.Pins )
			if ( p.Reference == GunSlot ) pins[(p.Slot, p.Marker)] = (p.At( frame ), p.OffsetAt( frame ));
		if ( blend >= 1 ) return;
		float t = blend * blend * (3 - 2 * blend);
		foreach ( var k in pinsFrom.Keys.Union( pins.Keys ).ToArray() )
		{
			bool was = pinsFrom.TryGetValue( k, out var a ), now = pins.TryGetValue( k, out var b );
			if ( !was ) a.Place = b.Place;
			if ( !now ) b.Place = a.Place;
			pins[k] = (MathX.Lerp( a.Weight, b.Weight, t ), new Transform( Vector3.Lerp( a.Place.Position, b.Place.Position, t ), Rotation.Slerp( a.Place.Rotation, b.Place.Rotation, t ) ));
		}
	}

	/// <summary>
	/// Puts the wrists where the clip holds them to the gun: the game's own way of fitting one clip to
	/// guns of different shapes. The places are taken from the gun as it is posed now, moving parts included.
	/// </summary>
	void HoldGun( GunRig rig )
	{
		pose.CopyTo( held, 0 );
		if ( !rig.IsValid() ) return;
		foreach ( var ((slot, marker), (weight, offset)) in pins )
		{
			if ( weight <= 0 || slot is not (LeftWristSlot or RightWristSlot) || rig.Marker( marker ) is not { } place ) continue;
			var hand = pose[slot == LeftWristSlot ? OtherHandSlot : GunSlot];
			var wanted = hand.ToLocal( pose[GunSlot].ToWorld( new Transform( place.Position / Scale, place.Rotation ).ToWorld( offset ) ) );
			held[slot] = new Transform( Vector3.Lerp( held[slot].Position, wanted.Position, weight ), Rotation.Slerp( held[slot].Rotation, wanted.Rotation, weight ) );
		}
	}

	const int LeftWristSlot = 9, RightWristSlot = 10;
	readonly Transform[] held = new Transform[ArmRig.SlotCount];

	/// <summary>Applies to a hold the change a clip makes from its own reference hold.</summary>
	static Transform Move( Transform hold, Transform reference, Transform now ) => new(
		hold.Position + (now.Position - reference.Position),
		now.Rotation * reference.Rotation.Inverse * hold.Rotation );

	/// <summary>Poses the gun's own parts to match.</summary>
	public void PoseGun( GunRig rig )
	{
		if ( !rig.IsValid() ) return;
		var gun = gunTag != 0 ? Clip( gunTag ) : null;
		if ( gun is null || clip is null ) { rig.Hold( 0, 0 ); return; }
		// The pair is authored together: usually to the same frame count, give or take one.
		float f = Math.Abs( gun.Frames - clip.Frames ) <= 3 && clip.Frames > 1 ? frame * (gun.Frames - 1) / (clip.Frames - 1) : MathF.Min( frame, gun.Frames - 1 );
		rig.Hold( gunTag, f );
	}

	/// <summary>Poses the arms round the gun, which must have been posed first; their renderer sits at the camera.</summary>
	public void PoseArms( SkinnedModelRenderer arms, GunRig gun )
	{
		if ( !arms.IsValid() || arms.Model is null || body is null || !hasPose ) return;
		HoldGun( gun );
		ArmRig.Solve( body, held, bones );
		var modelBones = arms.Model.Bones;
		for ( int i = 0; i < body.Count; i++ )
		{
			var bone = modelBones.GetBone( boneNames[i] );
			if ( bone is not null ) arms.SetBoneTransform( bone, new Transform( bones[i].Position * Scale, bones[i].Rotation ) );
		}
	}
}
