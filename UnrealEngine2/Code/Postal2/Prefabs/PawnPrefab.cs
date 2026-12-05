using System.Collections.Generic;
using Sandbox;
using Sandbox.Animation;
using Sandbox.Mounting;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace UnrealEngine2.Postal2.Npcs;

internal sealed class PawnPrefab( string title, PawnCatalog.Defaults data, string graph, string deathGraph,
	string[] headSkins, Transform headTransform, bool staticHead, string closeGun, string farGun, float witnessRange, VomitStream.Settings vomit ) : ResourceLoader<GameMount>
{
	internal readonly record struct Attachment( string Bone, Transform Transform, float DamageScale );

	protected override object Load()
	{
		var path = $"mount://{Host.Ident}/{data.Model}";
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title )
			.WithMetadata( "Group", Host.Title ).WithMetadata( "PreviewModel", path ).WithMetadata( "PreviewSequence", data.Idle );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
			root.Tags.Add( "npc", "removable" );
			var visual = new GameObject( root, true, "Model" ).AddComponent<SkinnedModelRenderer>();
			visual.Model = Model.Load( path );
			var bounds = visual.Model.Bounds;
			var radius = data.Radius > 0 ? data.Radius : System.MathF.Min( bounds.Size.x, bounds.Size.y ) * 0.5f * data.Scale;
			var height = data.Height > 0 ? data.Height : bounds.Size.z * data.Scale;
			// Map-scripted bosses can omit the pawn cylinder entirely.
			visual.LocalPosition = Vector3.Up * (data.Height > 0 ? height * 0.5f : -bounds.Mins.z * data.Scale);
			visual.LocalScale = Vector3.One * data.Scale;
			visual.UseAnimGraph = true;
			visual.Animation.Graph = Graph.Load( $"mount://{Host.Ident}/{graph}" );
			Base.ModelSkins.Apply( visual, Host.Ident, data.Skins );
			visual.GameObject.AddComponent<Base.AnimationSounds>();
			ModelRenderer face = null;
			if ( data.Head is not null )
			{
				visual.CreateBoneObjects = true;
				var bone = visual.GetBoneObject( data.HeadBone );
				if ( bone is null ) return null;
				var attached = new GameObject( bone, true, "Head" ) { LocalTransform = headTransform };
				face = staticHead ? attached.AddComponent<ModelRenderer>() : attached.AddComponent<SkinnedModelRenderer>();
				face.Model = Model.Load( $"mount://{Host.Ident}/{data.Head}" );
				Base.ModelSkins.Apply( face, Host.Ident, headSkins );
			}
			foreach ( var accessory in data.Accessories )
			{
				var mesh = accessory.Mesh ?? accessory.StaticMesh;
				if ( accessory.Inactive || mesh is null ) continue;
				var socket = accessory.Bone is null or "None" ? "MALE01 r hand" : accessory.Bone;
				var owner = accessory.OnHead || socket == "NODE_Parent" ? face : visual;
				if ( owner is null ) continue;
				GameObject bone;
				if ( owner.Model.Attachments.Get( socket ) is not null )
				{
					owner.CreateAttachments = true;
					bone = owner.GetAttachmentObject( socket );
				}
				else if ( owner is SkinnedModelRenderer skeleton )
				{
					skeleton.CreateBoneObjects = true;
					bone = skeleton.GetBoneObject( socket );
				}
				else continue;
				if ( bone is null ) continue;
				var obj = new GameObject( bone, true, "Accessory" );
				if ( accessory.Scale != 0 ) obj.LocalScale = Vector3.One * accessory.Scale;
				ModelRenderer item = accessory.Mesh is null ? obj.AddComponent<ModelRenderer>() : obj.AddComponent<SkinnedModelRenderer>();
				item.Model = Model.Load( $"mount://{Host.Ident}/{mesh}" );
				if ( mesh == data.Shield )
				{
					var shield = obj.AddComponent<ManualHitbox>();
					shield.Target = root;
						shield.Shape = ManualHitbox.HitboxShape.Box;
					shield.CenterA = item.Model.Bounds.Center;
					shield.CenterB = item.Model.Bounds.Size;
					shield.HitboxTags.Add( "shield" );
				}
				if ( accessory.Skin is not null ) Base.ModelSkins.Apply( item, Host.Ident, [accessory.Skin] );
			}
			if ( data.BoltModel is not null && data.Boltons is not null )
			{
				visual.CreateBoneObjects = true;
				var part = Model.Load( $"mount://{Host.Ident}/{data.BoltModel}" );
				foreach ( var attachment in data.Boltons )
				{
					if ( visual.GetBoneObject( attachment.Bone ) is not { } bone ) continue;
					var attached = new GameObject( bone, true, "Attachment" ) { LocalTransform = attachment.Transform };
					attached.AddComponent<ModelRenderer>().Model = part;
				}
			}
			var surface = Surface.FindByName( data.Surface );
			if ( height >= radius * 2 )
			{
				var hull = root.AddComponent<CapsuleCollider>();
				hull.Surface = surface;
				hull.Radius = radius;
				hull.Start = Vector3.Up * radius;
				hull.End = Vector3.Up * (height - radius);
			}
			else
			{
				var hull = root.AddComponent<BoxCollider>();
				hull.Surface = surface;
				hull.Center = Vector3.Up * (height * 0.5f);
				hull.Scale = new( radius * 2, radius * 2, height );
			}
			var body = root.AddComponent<Rigidbody>();
			body.AngularDamping = 2;
			body.Locking = new() { Pitch = true, Roll = true };
			var agent = root.AddComponent<NavMeshAgent>();
			agent.Radius = radius;
			agent.Height = height;
			if ( data.Acceleration > 0 ) agent.Acceleration = data.Acceleration;
			var movement = root.AddComponent<NavigationLayer>();
			movement.WalkSpeed = data.Speed * data.WalkingPct;
			movement.RunSpeed = data.Speed;
			bool witness = data.Walk is not null && !data.Immune && (data.BystanderResponse || data.PoliceResponse);
			bool hearsDanger = !data.IgnoresSenses && !data.IgnoresHearing;
			bool dogHearsDanger = data.BiteDamage > 0 && hearsDanger;
			if ( farGun is not null || witness || dogHearsDanger ) root.AddComponent<SensesLayer>();
			if ( farGun is not null || data.CanCarryFirearms )
			{
				root.AddComponent<BaseNpcInventory>();
				visual.CreateBoneObjects = true;
			}
			var npc = root.AddComponent<MountedPawn>();
			npc.CatScareSpeed = data.Feline ? 0 : System.MathF.Max( data.Speed, data.GroundSpeedMax );
			if ( data.Feline )
			{
				npc.Cat = root.AddComponent<CatchableCat>();
				npc.Cat.Pickup = GameObject.GetPrefab( $"mount://{Host.Ident}/entities/items/cat.prefab" );
				root.Tags.Add( "postal2_cat" );
				npc.Cat.PickupSound = data.CatPickupSound;
				npc.Cat.FriendlyCalls = data.FriendlyCatCalls;
				npc.Cat.SniffSound = data.Sniff;
				npc.StandDuration = Clip.Load( $"{path}/{data.Idle}.anim" )?.Duration ?? 0;
				npc.Cat.SniffDuration = Clip.Load( $"{path}/sniff.anim" )?.Duration ?? 0;
				npc.Cat.Purr = data.Purr;
				npc.Cat.Meows = data.Meows;
				npc.Cat.SitDownTime = Clip.Load( $"{path}/sit_in.anim" )?.Duration ?? 0;
				npc.Cat.SitTime = Clip.Load( $"{path}/sit_on.anim" )?.Duration ?? 0;
				npc.Cat.StandUpTime = Clip.Load( $"{path}/sit_out.anim" )?.Duration ?? 0;
				npc.Cat.LieDownTime = Clip.Load( $"{path}/lay_in.anim" )?.Duration ?? 0;
				npc.Cat.RestTime = Clip.Load( $"{path}/lay_on.anim" )?.Duration ?? 0;
				npc.Cat.GetUpTime = Clip.Load( $"{path}/lay_out.anim" )?.Duration ?? 0;
				npc.Cat.Hiss = data.Hiss;
				npc.Cat.HearsDanger = hearsDanger;
				npc.Cat.HissDuration = Clip.Load( $"{path}/hiss.anim" )?.Duration ?? 0;
				var senses = root.GetOrAddComponent<SensesLayer>();
				senses.SightRange = 1024 * Units.InchesPerUnit;
				senses.FieldOfView = 360;
			}
			if ( farGun is not null )
			{
				npc.FarFirearm = $"mount://{Host.Ident}/entities/weapons/{farGun}.prefab".ToLowerInvariant();
				npc.CloseFirearm = $"mount://{Host.Ident}/entities/weapons/{closeGun}.prefab".ToLowerInvariant();
				npc.WeaponChangeDistance = data.WeaponChangeDistance * Units.InchesPerUnit;
			}
			if ( data.ReportsDeath && !data.Animal )
			{
				npc.BodyNoticeRadius = Host.DeadBodyMarker.Range;
				npc.BodyNoticeInterval = Host.DeadBodyMarker.Interval;
			}
			if ( witness && !data.IgnoresSenses )
			{
				float range = data.SafeRange * (2 - data.PainThreshold.Clamp( 0, 1 ));
				npc.BodyApproachDistance = System.MathF.Max( 150, range ) * Units.InchesPerUnit;
				if ( data.BystanderResponse ) npc.Carnage = data.Carnage;
				npc.Reactivity = data.Reactivity;
			}
			npc.Police = data.PoliceResponse;
			if ( npc.Police )
			{
				npc.Commands = data.PoliceCommands;
				npc.Anger = data.Anger;
				npc.Temper = data.Temper;
				npc.Reactivity = data.Reactivity;
			}
			if ( data.PersonController && data.Walk is not null && !data.Immune ) root.AddComponent<BystanderContact>();
			npc.WitnessRange = hearsDanger && (witness || data.BiteDamage > 0) ? witnessRange : 0;
			if ( witness && !data.DogFriend && hearsDanger )
			{
				npc.DogAttackRange = Host.AnimalAttackRange;
				npc.AttackAnimal = data.AttackAnimal;
			}
			npc.ViolenceTolerance = data.ViolenceTolerance;
			npc.Patience = data.Patience;
			npc.Courage = data.Courage;
			npc.Curiosity = data.Curiosity;
			if ( witness && !data.IgnoresSenses && data.DonutLove > 0 )
			{
				npc.DonutLove = data.DonutLove;
				npc.RecognizesTaintedFood = data.RecognizesTaintedFood;
				npc.Hmm = data.Hmm;
				npc.AfterEating = data.AfterEating;
			}
			if ( data.TellsOffPetitioners && hearsDanger ) npc.TellOffLines = data.TellOffLines;
			npc.AnswersQuestions = (data.PersonController && !data.IgnoresTalker && (data.PoliceResponse || hearsDanger)) || npc.TellOffLines is { Length: > 0 };
			if ( witness && npc.AnswersQuestions )
			{
				npc.InsultReplies = data.InsultReplies;
				npc.TalkBeforeFighting = data.TalkBeforeFighting;
			}
			if ( witness && data.BystanderResponse )
			{
				if ( !data.NoExtendedAnims && !data.TellsOffPetitioners )
				{
					var laughs = new List<MountedPawn.ReplyGesture>();
					foreach ( var name in PawnCatalog.LaughGestures )
						if ( LocomotionGraph.FindClipPath( Host, path, name, data.CoreAnimation, data.ExtraAnimation, data.LinkedAnimations ) is { } clipPath && Clip.Load( clipPath ) is { } clip )
							laughs.Add( new( name, clip.Duration ) );
					npc.LaughGestures = laughs.ToArray();
				}
				if ( !data.NoExtendedAnims && LocomotionGraph.FindBodyKick( Host, path, data.CoreAnimation, data.ExtraAnimation, data.LinkedAnimations ) is { } kick )
				{
					npc.BodyKickDuration = kick.Duration / LocomotionGraph.BodyKickSpeed;
					npc.Conscience = data.Conscience;
					npc.KickDead = data.KickDead;
				}
				npc.Confidence = data.Confidence;
				npc.Greeting = data.Greeting;
				npc.SmallTalk = data.SmallTalk;
				npc.Talkative = data.Talkative;
			}
			if ( data.PersonController )
			{
				npc.CallCat = data.CallCat;
				npc.HateCat = data.HateCat;
			}
			npc.Rebel = data.Rebel;
			npc.PlayerIsFriend = data.PlayerIsFriend;
			npc.PlayerIsEnemy = data.PlayerIsEnemy;
			if ( data.PlayerIsEnemy && data.BystanderResponse && !data.IgnoresSenses )
			{
				npc.RecognitionRange = Host.PlayerVisibilityRange;
				npc.RecognitionLines = data.RecognizesEnemy;
				npc.RiotMode = data.RiotMode;
			}
			npc.DogFriend = data.DogFriend;
			npc.RefusesDonations = data.RefusesDonations;
			npc.GunCrazy = data.GunCrazy;
			npc.SwitchWeaponFrequency = data.SwitchWeaponFrequency;
			npc.Screams = data.Screams;
			if ( witness ) npc.FireScreams = data.FireScreams;
			npc.Surprised = data.Surprised;
			npc.Disgusted = data.Disgusted;
			npc.PhotoReaction = data.PhotoReaction;
			if ( witness )
			{
				if ( !data.PoliceResponse ) npc.WetReaction = data.WetReaction;
				if ( data.VomitSequence is { } sequence && LocomotionGraph.FindClipPath( Host, path, sequence, data.CoreAnimation, data.ExtraAnimation, data.LinkedAnimations ) is { } clipPath )
				{
					npc.VomitDuration = Clip.Load( clipPath )?.Duration ?? 0;
					npc.VomitSequence = sequence;
					if ( face is SkinnedModelRenderer head && head.Model.Bones.GetBone( "lower_lip" ) is not null )
					{
						var stream = visual.GameObject.AddComponent<VomitStream>();
						stream.Head = head;
						stream.Prefab = GameObject.GetPrefab( $"mount://{Host.Ident}/{vomit.Effect}" );
						stream.SplashPrefab = GameObject.GetPrefab( $"mount://{Host.Ident}/{vomit.Splash}" );
						stream.Acceleration = stream.Prefab.GetComponentInChildren<Base.StripRenderer>( true ).Effect.ForceDirection;
						stream.Samples = vomit.Samples;
						stream.Interval = vomit.Interval;
						stream.Speed = vomit.Speed * Units.InchesPerUnit;
						stream.Lift = vomit.Lift * Units.InchesPerUnit;
						stream.Variance = vomit.Variance * Units.InchesPerUnit;
					}
					npc.Stomach = data.Stomach;
					npc.NauseaSounds = data.NauseaSounds;
					npc.VomitSounds = data.VomitSounds;
				}
			}
			npc.PetitionReplies = data.PetitionReplies;
			npc.Animal = data.Animal;
			npc.Authority = data.Authority;
			npc.FriendOfAuthority = data.FriendOfAuthority;
			if ( data.CollisionModel is not null && data.CollisionBoltons is not null )
			{
				visual.CreateBoneObjects = true;
				var box = Model.Load( $"mount://{Host.Ident}/{data.CollisionModel}" ).Bounds;
				npc.RegionDamage = new();
				foreach ( var region in data.CollisionBoltons )
				{
					if ( visual.GetBoneObject( region.Bone ) is not { } bone ) continue;
					var frame = region.Transform;
					// The collision actors have independent world sizes and offsets in Unreal.
					frame.Position /= data.Scale;
					var obj = new GameObject( bone, true, "Damage region" ) { LocalTransform = frame.WithScale( 1 ) };
					var hitbox = obj.AddComponent<ManualHitbox>();
					hitbox.Target = root;
					hitbox.Shape = ManualHitbox.HitboxShape.Box;
					hitbox.CenterA = box.Center * region.Transform.Scale;
					hitbox.CenterB = box.Size * region.Transform.Scale;
					var tag = region.Bone.ToLowerInvariant().Replace( ' ', '_' );
					hitbox.HitboxTags.Add( tag );
					npc.RegionDamage[tag] = region.DamageScale;
				}
			}
			npc.DisplayName = title;
			if ( (data.BiteDamage > 0 || data.ShakesOffFire) && Clip.Load( $"{path}/attack.anim" ) is { } bite )
			{
				npc.BiteDuration = bite.Duration / 1.5f;
				npc.BiteSound = data.MeanBark;
				npc.ShakesOffFire = data.ShakesOffFire;
			}
			if ( data.BiteDamage > 0 && npc.BiteDuration > 0 )
			{
				visual.CreateBoneObjects = true;
				root.Tags.Add( "postal2_dog" );
				root.AddComponent<DogContact>();
				if ( Clip.Load( $"{path}/lay_in.anim" ) is { } down && Clip.Load( $"{path}/lay_on.anim" ) is { } lying
					&& Clip.Load( $"{path}/lay_out.anim" ) is { } up ) npc.RestDurations = new( down.Duration, lying.Duration, up.Duration );
				npc.CannotTrain = data.CannotTrain;
				npc.SparesDogFriends = data.SparesDogFriends;
				npc.HateGangTag = data.HateGangTag;
				if ( data.HateGangTag is { Length: > 0 } ) root.GetOrAddComponent<SensesLayer>().FieldOfView = 360;
				npc.LimpsWhenOwnerHits = data.SuperChamp;
				npc.AlwaysLoyal = data.SuperChamp;
				npc.HurtIdleDuration = Host.HasSequence( path, "limp" ) ? Clip.Load( $"{path}/limp.anim" )?.Duration ?? 0
					: data.Whimper is null ? 0 : Host.ReadSoundDuration( data.Whimper );
				npc.TrotSpeed = data.Speed * data.TrottingPct;
				npc.Mouth = visual.GetBoneObject( data.MouthBone );
				npc.FoodCrumbs = GameObject.GetPrefab( $"mount://{Host.Ident}/effects/FX/FoodCrumbs.prefab" );
				npc.BiteDamage = data.BiteDamage;
				npc.PounceSpeed = data.PounceSpeed;
				npc.PounceSounds = data.BitingSounds;
				npc.Barks = data.Barks;
				npc.SniffSound = data.Sniff;
				npc.Growls = data.Growls;
				npc.JumpDuration = Clip.Load( $"{path}/pounce.anim" ).Duration / data.PounceRate;
				npc.StandDuration = Clip.Load( $"{path}/{data.Idle}.anim" ).Duration;
				npc.BarkDuration = Clip.Load( $"{path}/bark.anim" ).Duration;
			}
			npc.Whimper = data.Whimper;
			npc.Gang = data.Gang;
			if ( data.BystanderResponse )
			{
				npc.FleeBelowHealth = data.Health * (1 - data.PainThreshold);
				npc.SafeDistance = System.MathF.Max( 150, data.SafeRange * (2 - data.PainThreshold.Clamp( 0, 1 )) ) * Units.InchesPerUnit;
				npc.FriendlyDamageRemaining = data.PlayerIsFriend ? data.FriendDamageThreshold : 0;
			}
			npc.Stationary = data.Walk is null;
			if ( deathGraph is not null ) npc.DeathGraph = $"mount://{Host.Ident}/{deathGraph}";
			npc.Health = data.Health;
			npc.HurtSounds = data.HurtSounds;
			npc.Complains = data.Complains;
			npc.DeathSounds = data.DeathSounds;
			npc.HitStrength = data.HitStrength;
			npc.RandomHitPoses = data.HitPoses?.Length ?? 0;
			npc.IdleChance = data.IdleChance;
			npc.IdleSounds = data.IdleSounds;
			npc.IdleInterval = data.IdleInterval;
			if ( data.IdleChance > 0 && data.IdleSounds is { Length: > 0 } && Clip.Load( $"{path}/{data.Idle}.anim" ) is { } idle )
				npc.IdleInterval = new Vector2( idle.Duration, idle.Duration );
			if ( data.WalkSteps is { Length: > 0 } && data.RunSteps is { Length: > 0 } )
			{
				var steps = visual.GameObject.AddComponent<RaptorFootsteps>();
				steps.Walk = data.WalkSteps;
				steps.Run = data.RunSteps;
			}
			npc.FireScale = data.CowBoss ? 0 : data.FireScale;
			npc.RunsFromFire = data.RunsFromFire || (!data.Animal && npc.FireScale == 1);
			if ( data.CanPatFire && LocomotionGraph.FindClipPath( Host, path, "s_flames", data.CoreAnimation, data.ExtraAnimation, data.LinkedAnimations ) is { } pat )
				npc.PatFireDuration = Clip.Load( pat )?.Duration ?? 0;
			if ( data.CanIgnite )
				npc.BodyFirePrefab = GameObject.GetPrefab( $"mount://{Host.Ident}/{BodyFirePrefab.AssetPath}" );
			npc.AnthraxScale = data.CowBoss ? 0 : data.AnthraxScale;
			npc.PainInterval = data.PainInterval;
			npc.ShockImmune = data.ShockScale == 0;
			npc.Armor = data.Armor;
			npc.MaxHealth = data.Health;
			npc.RifleHeadHeight = (1 + data.HeadRatio) * height * 0.5f;
			npc.RifleHeadScale = data.RifleHeadScale;
			npc.ForbidRagdoll = data.ForbidRagdoll;
			npc.Immune = data.Immune;
			npc.DamageScale = data.DamageScale;
			npc.TakesHitsWithoutDamage = data.TakesHitsWithoutDamage;
			npc.EyeHeight = height * 0.8f;
			npc.Renderer = visual;
		}
		return builder.Create();
	}
}
