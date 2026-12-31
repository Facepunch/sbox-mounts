namespace IWEngine.WorldAtWar.Formats;

/// <summary>
/// World at War zone structure layouts: which pointers each structure holds and how much data follows them.
/// One structure per line, read by ZoneLayout. Generated from the published structure facts of the format.
/// </summary>
static class ZoneLayoutData
{
	public const string Text = """
pools 1:PhysPreset:0:1:4 2:PhysConstraints:2:1:4 3:DestructibleDef:6:1:4 4:XAnimParts:11:1:4 5:XModel:20:1:4 6:Material:23:1:4 7:TechniqueSet:29:1:4 8:Image:31:1:4 9:Sound:36:1:4 10:LoadedSound:32:1:4 11:ClipMap:74:1:4 12:ClipMapPvs:74:1:4 13:ComWorld:40:1:4 14:GameWorldSp:44:1:4 15:GameWorldMp:45:1:4 16:MapEnts:46:1:4 17:GfxWorld:65:1:4 18:LightDef:47:1:4 20:Font:83:1:4 21:MenuList:96:1:4 22:Menu:95:1:4 23:Localize:82:1:4 24:Weapon:98:1:4 25:SndDriverGlobals:37:1:4 26:Fx:79:1:4 27:ImpactFx:81:1:4 32:RawFile:84:1:4 33:StringTable:85:0:4 34:PackIndex:86:1:4
PhysPreset T 0 S { L p:0:0 #48 } P 4 X p:0:0 X p:28:0 O
PhysConstraint T 1 S { L p:0:0 #152 } X p:20:0 X p:36:0 A 23 1 4 p:140:0
PhysConstraints T 2 S { L p:0:0 #2440 } P 4 X p:0:0 N #16 F { C 1 p:8:152 0 } O
SndAliasCustom T 3 S { L p:0:0 #4 } N #1 M p:0:0 0 0 #4 { L b:0:0 #4 X b:0:0 }
DestructibleModel T 4 S { L p:0:0 #40 } A 20 1 4 p:0:0 A 79 1 4 p:12:0 C 3 p:16:0 0 X p:20:0 X p:24:0 N #3 F { A 20 1 4 p:28:4 }
DestructiblePiece T 5 S { L p:0:0 #248 } N #5 F { C 4 p:0:40 0 } X p:200:0 A 2 1 4 p:224:0 C 3 p:232:0 0 A 79 1 4 p:236:0 C 3 p:240:0 0
DestructibleDef T 6 S { L p:0:0 #20 } P 4 X p:0:0 A 20 1 4 p:4:0 N r:6:8:I32 M p:12:0 0 0 #4 { L b:0:0 * n #248 F { C 5 b:0:248 0 } } O
XAnimIndices T 7 S { L p:0:0 #4 } I < r:11:14:U16 #256 { N r:11:36:U32 M p:0:0 0 0 #1 { L b:0:0 * n #1 } } { N r:11:36:U32 M p:0:0 0 0 #2 { L b:0:0 * n #2 } }
XAnimPartTrans T 8 S { L p:0:0 #4 } I > r:8:0:U16 #0 { L p:4:0 #28 I < r:11:14:U16 #256 { L p:32:0 + r:8:0:U16 #1 } { L p:32:0 * + r:8:0:U16 #1 #2 } I r:8:2:U8 { N + r:8:0:U16 #1 M p:28:0 0 0 #1 { L b:0:0 * n #3 } } { N + r:8:0:U16 #1 M p:28:0 0 0 #4 { L b:0:0 * n #6 } } } { L p:4:0 #12 }
XAnimDeltaPartQuat T 9 S { L p:0:0 #4 } I > r:9:0:U16 #0 { L p:4:0 #4 I < r:11:14:U16 #256 { L p:8:0 + r:9:0:U16 #1 } { L p:8:0 * + r:9:0:U16 #1 #2 } N + r:9:0:U16 #1 M p:4:0 0 0 #4 { L b:0:0 * n #4 } } { L p:4:0 #4 }
XAnimDeltaPart T 10 S { L p:0:0 #8 } N #1 M p:0:0 0 0 #4 { C 8 b:0:0 1 } N #1 M p:4:0 0 0 #4 { C 9 b:0:0 1 }
XAnimParts T 11 S { L p:0:0 #88 } P 4 X p:0:0 N r:11:27:U8 M p:48:0 0 0 #2 { L b:0:0 * n #2 } N r:11:28:U8 M p:80:0 0 0 #4 { L b:0:0 * n #8 } N #1 M p:84:0 0 0 #4 { C 10 b:0:0 1 } N r:11:4:U16 M p:52:0 0 0 #1 { L b:0:0 * n #1 } N r:11:6:U16 M p:56:0 0 0 #2 { L b:0:0 * n #2 } N r:11:8:U16 M p:60:0 0 0 #4 { L b:0:0 * n #4 } N r:11:32:U32 M p:64:0 0 0 #2 { L b:0:0 * n #2 } N r:11:10:U16 M p:68:0 0 0 #1 { L b:0:0 * n #1 } N r:11:12:U16 M p:72:0 0 0 #4 { L b:0:0 * n #4 } C 7 p:76:0 0 O
cbrushside_t T 12 S { L p:0:0 #12 } N #1 M p:0:0 0 0 #4 { L b:0:0 #20 }
BrushWrapper T 13 S { L p:0:0 #96 } N r:13:28:U32 M p:32:0 0 0 #4 { L b:0:0 * n #12 F { C 12 b:0:12 0 } } N r:13:80:I32 M p:48:0 0 0 #1 { L b:0:0 * n #1 } N r:13:72:U32 M p:76:0 0 0 #4 { L b:0:0 * n #12 } N r:13:28:U32 M p:84:0 0 0 #4 { L b:0:0 * n #20 }
PhysGeomInfo T 14 S { L p:0:0 #68 } N #1 M p:0:0 0 0 #4 { L b:0:0 * n #96 F { C 13 b:0:96 0 } }
PhysGeomList T 15 S { L p:0:0 #20 } N r:15:0:U32 M p:4:0 0 0 #4 { L b:0:0 * n #68 F { C 14 b:0:68 0 } }
XSurfaceCollisionTree T 16 S { L p:0:0 #40 } N r:16:24:U32 M p:28:0 0 0 #16 { L b:0:0 * n #16 } N r:16:32:U32 M p:36:0 0 0 #2 { L b:0:0 * n #2 }
XRigidVertList T 17 S { L p:0:0 #12 } N #1 M p:8:0 0 0 #4 { L b:0:0 * n #40 F { C 16 b:0:40 0 } }
XSurface T 18 S { L p:0:0 #64 } N + + + r:18:16:I16 * #3 r:18:18:I16 * #5 r:18:20:I16 * #7 r:18:22:I16 M p:24:0 0 0 #2 { L b:0:0 * n #2 } P 4 N r:18:2:U16 M p:28:0 0 0 #16 { L b:0:0 * n #32 } O N r:18:36:U32 M p:40:0 0 0 #4 { L b:0:0 * n #12 F { C 17 b:0:12 0 } } P 4 N r:18:4:U16 M p:12:0 0 0 #16 { L b:0:0 * n #6 } O
XModelCollSurf_s T 19 S { L p:0:0 #44 } N r:19:4:I32 M p:0:0 0 0 #4 { L b:0:0 * n #48 }
XModel T 20 S { L p:0:0 #228 } P 4 X p:0:0 N r:20:4:U8 M p:8:0 0 0 #2 { L b:0:0 * n #2 } N - r:20:4:U8 r:20:5:U8 M p:12:0 0 0 #1 { L b:0:0 * n #1 } N - r:20:4:U8 r:20:5:U8 M p:16:0 0 0 #2 { L b:0:0 * n #8 } N * - r:20:4:U8 r:20:5:U8 #4 M p:20:0 0 0 #4 { L b:0:0 * n #4 } N r:20:4:U8 M p:24:0 0 0 #1 { L b:0:0 * n #1 } N r:20:4:U8 M p:28:0 0 0 #4 { L b:0:0 * n #32 } N r:20:6:U8 M p:32:0 0 0 #4 { L b:0:0 * n #64 F { C 18 b:0:64 0 } } N r:20:6:U8 M p:36:0 0 0 #4 { L b:0:0 * n #4 F { A 23 1 4 b:0:4 } } N r:20:156:I32 M p:152:0 0 0 #4 { L b:0:0 * n #44 F { C 19 b:0:44 0 } } N r:20:4:U8 M p:164:0 0 0 #4 { L b:0:0 * n #40 } A 0 1 4 p:212:0 N #1 M p:216:0 0 0 #4 { L b:0:0 * n #20 F { C 15 b:0:20 0 } } N #1 M p:220:0 0 0 #4 { L b:0:0 * n #20 F { C 15 b:0:20 0 } } A 2 1 4 p:224:0 O
water_t T 21 S { L p:0:0 #68 } N * r:21:16:I32 r:21:12:I32 M p:4:0 0 0 #4 { L b:0:0 * n #8 } N * r:21:16:I32 r:21:12:I32 M p:8:0 0 0 #4 { L b:0:0 * n #4 } A 31 1 4 p:64:0
MaterialTextureDef T 22 S { L p:0:0 #16 } I == r:22:7:U8 #11 { N #1 M p:12:0 0 0 #4 { C 21 b:0:0 1 } } { A 31 1 4 p:12:0 }
Material T 23 S { L p:0:0 #112 } P 4 X p:0:0 A 29 1 4 p:96:0 N r:23:91:U8 M p:100:0 0 0 #4 { L b:0:0 * n #16 F { C 22 b:0:16 0 } } N r:23:92:U8 M p:104:0 0 0 #16 { L b:0:0 * n #32 } N r:23:93:U8 M p:108:0 0 0 #4 { L b:0:0 * n #8 } O
MaterialPixelShader T 24 S { L p:0:0 #16 } X p:0:0 N r:24:12:U16 M p:8:0 0 0 #4 { L b:0:0 * n #4 }
MaterialVertexShader T 25 S { L p:0:0 #16 } X p:0:0 N r:25:12:U16 M p:8:0 0 0 #4 { L b:0:0 * n #4 }
MaterialShaderArgument T 26 S { L p:0:0 #8 } I || == r:26:0:U16 #1 == r:26:0:U16 #7 { N #1 M p:4:0 0 0 #4 { L b:0:0 #16 } } { }
MaterialPass T 27 S { L p:0:0 #20 } N #1 M p:0:0 0 0 #4 { L b:0:0 * n #104 } N #1 M p:4:0 0 0 #4 { L b:0:0 * n #16 F { C 25 b:0:16 0 } } N #1 M p:8:0 0 0 #4 { L b:0:0 * n #16 F { C 24 b:0:16 0 } } N + + r:27:12:U8 r:27:13:U8 r:27:14:U8 M p:16:0 0 0 #4 { L b:0:0 * n #8 F { C 26 b:0:8 0 } }
MaterialTechnique T 28 S { L p:0:0 #8 } N r:28:6:U16 L p:8:0 * n #20 F { C 27 p:8:20 0 } X p:0:0
MaterialTechniqueSet T 29 S { L p:0:0 #248 } P 4 X p:0:0 N #59 F { M p:12:4 0 0 #4 { C 28 b:0:0 1 } } O
GfxImageLoadDef T 30 S { L p:0:0 #16 } L p:16:0 r:30:12:U32
GfxImage T 31 S { L p:0:0 #36 } P 4 X p:32:0 P 0 M p:4:0 0 0 #4 { C 30 b:0:0 1 } O O
LoadedSound T 32 S { L p:0:0 #12 } P 4 X p:0:0 N r:32:8:I32 M p:4:0 0 0 #1 { L b:0:0 n } O
PrimedSound T 33 S { L p:0:0 #12 } X p:0:0 P 5 N r:33:8:U32 M p:4:0 0 0 #2048 { L b:0:0 n } O
SoundFile T 34 S { L p:0:0 #20 } I == r:34:0:U8 #1 { A 32 1 4 p:4:0 } { X p:8:0 X p:12:0 N #1 M p:16:0 0 0 #4 { C 33 b:0:0 1 } }
snd_alias_t T 35 S { L p:0:0 #184 } X p:0:0 X p:8:0 X p:12:0 X p:16:0 N #1 M p:20:0 0 0 #4 { L b:0:0 * n #20 F { C 34 b:0:20 0 } }
snd_alias_list_t T 36 S { L p:0:0 #12 } P 4 X p:0:0 N r:36:8:I32 M p:4:0 0 0 #4 { L b:0:0 * n #184 F { C 35 b:0:184 0 } } O
SndDriverGlobals T 37 S { L p:0:0 #23556 } P 4 X p:0:0 O
ComPrimaryLight T 38 S { L p:0:0 #72 } X p:68:0
ComBurnableCell T 39 S { L p:0:0 #12 } N #32 M p:8:0 0 0 #1 { L b:0:0 * n #1 }
ComWorld T 40 S { L p:0:0 #64 } P 4 X p:0:0 N r:40:8:U32 M p:12:0 0 0 #4 { L b:0:0 * n #72 F { C 38 b:0:72 0 } } N r:40:32:U32 M p:36:0 0 0 #4 { L b:0:0 * n #8 } N r:40:56:U32 M p:60:0 0 0 #4 { L b:0:0 * n #12 F { C 39 b:0:12 0 } } O
pathnode_t T 41 S { L p:0:0 #128 } N r:41:62:U16 M p:64:0 0 0 #4 { L b:0:0 * n #12 }
pathnode_tree_t T 42 S { L p:0:0 #16 } I >= r:42:0:I32 #0 { N #2 F { M p:8:4 0 0 #4 { C 42 b:0:0 1 } } } { N r:42:8:I32 M p:12:0 0 0 #2 { L b:0:0 * n #2 } }
PathData T 43 S { L p:0:0 #40 } N r:43:0:U32 M p:4:0 0 0 #4 { L b:0:0 * n #128 F { C 41 b:0:128 0 } } P 1 N r:43:0:U32 M p:8:0 0 0 #16 { L b:0:0 * n #16 } O N r:43:0:U32 M p:16:0 0 0 #2 { L b:0:0 * n #2 } N r:43:0:U32 M p:20:0 0 0 #2 { L b:0:0 * n #2 } N r:43:24:I32 M p:28:0 0 0 #1 { L b:0:0 * n #1 } N r:43:32:I32 M p:36:0 0 0 #4 { L b:0:0 * n #16 F { C 42 b:0:16 0 } }
GameWorldSp T 44 S { L p:0:0 #44 } P 4 X p:0:0 C 43 p:4:0 0 O
GameWorldMp T 45 S { L p:0:0 #44 } P 4 X p:0:0 C 43 p:4:0 0 O
MapEnts T 46 S { L p:0:0 #12 } P 4 X p:0:0 N r:46:8:I32 M p:4:0 0 0 #1 { L b:0:0 * n #1 } O
GfxLightDef T 47 S { L p:0:0 #16 } P 4 X p:0:0 A 31 1 4 p:4:0 O
GfxLight T 48 S { L p:0:0 #64 } A 47 1 4 p:60:0
GfxReflectionProbe T 49 S { L p:0:0 #16 } A 31 1 4 p:12:0
GfxAabbTree T 50 S { L p:0:0 #40 } N r:50:30:U16 M p:32:0 0 0 #2 { L b:0:0 * n #2 }
GfxPortal T 51 S { L p:0:0 #68 } N #1 M p:32:0 0 0 #4 { C 52 b:0:0 1 } N r:51:40:I8 M p:36:0 0 0 #4 { L b:0:0 * n #12 }
GfxCell T 52 S { L p:0:0 #56 } N r:52:24:I32 M p:28:0 0 0 #4 { L b:0:0 * n #40 F { C 50 b:0:40 0 } } N r:52:32:I32 M p:36:0 0 0 #4 { L b:0:0 * n #68 F { C 51 b:0:68 0 } } N r:52:40:I32 M p:44:0 0 0 #4 { L b:0:0 * n #4 } N r:52:48:I8 M p:52:0 0 0 #1 { L b:0:0 * n #1 }
GfxLightmapArray T 53 S { L p:0:0 #8 } A 31 1 4 p:0:0 A 31 1 4 p:4:0
MaterialMemory T 54 S { L p:0:0 #8 } A 23 1 4 p:0:0
GfxShadowGeometry T 55 S { L p:0:0 #12 } N r:55:0:U16 M p:4:0 0 0 #2 { L b:0:0 * n #2 } N r:55:2:U16 M p:8:0 0 0 #2 { L b:0:0 * n #2 }
GfxLightRegionHull T 56 S { L p:0:0 #80 } N r:56:72:U32 M p:76:0 0 0 #4 { L b:0:0 * n #20 }
GfxLightRegion T 57 S { L p:0:0 #8 } N r:57:0:U32 M p:4:0 0 0 #4 { L b:0:0 * n #80 F { C 56 b:0:80 0 } }
GfxStaticModelDrawInst T 58 S { L p:0:0 #92 } A 20 1 4 p:56:0
GfxSurface T 59 S { L p:0:0 #52 } A 23 1 4 p:20:0
GfxLightGrid T 60 S { L p:0:0 #56 } N + - R:60:0:U16 + #14 * r:60:20:U32 #2 R:60:0:U16 + #8 * r:60:20:U32 #2 #1 M p:28:0 0 0 #2 { L b:0:0 * n #2 } N r:60:32:U32 M p:36:0 0 0 #1 { L b:0:0 * n #1 } N r:60:40:U32 M p:44:0 0 0 #4 { L b:0:0 * n #4 } N r:60:48:U32 M p:52:0 0 0 #4 { L b:0:0 * n #168 }
GfxWorldDpvsPlanes T 61 S { L p:0:0 #16 } N r:65:8:I32 M p:4:0 0 0 #4 { L b:0:0 * n #20 } N r:65:12:I32 M p:8:0 0 0 #2 { L b:0:0 * n #2 } P 1 N * r:61:0:I32 #256 M p:12:0 0 0 #4 { L b:0:0 * n #4 } O
GfxWorldDpvsStatic T 62 S { L p:0:0 #100 } P 1 N r:62:0:U32 M p:40:0 0 0 #1 { L b:0:0 n } O P 1 N r:62:0:U32 M p:44:0 0 0 #1 { L b:0:0 n } O P 1 N r:62:0:U32 M p:48:0 0 0 #1 { L b:0:0 n } O P 1 N r:62:4:U32 M p:52:0 0 0 #1 { L b:0:0 n } O P 1 N r:62:4:U32 M p:56:0 0 0 #1 { L b:0:0 n } O P 1 N r:62:4:U32 M p:60:0 0 0 #1 { L b:0:0 n } O P 1 N * #2 r:62:32:U32 M p:64:0 0 0 #128 { L b:0:0 * n #4 } O N r:62:4:U32 M p:68:0 0 0 #2 { L b:0:0 * n #2 } N r:62:0:U32 M p:72:0 0 0 #4 { L b:0:0 * n #28 } N r:65:24:I32 M p:76:0 0 0 #4 { L b:0:0 * n #52 F { C 59 b:0:52 0 } } N r:65:240:I32 M p:80:0 0 0 #4 { L b:0:0 * n #32 } N r:62:0:U32 M p:84:0 0 0 #4 { L b:0:0 * n #92 F { C 58 b:0:92 0 } } P 1 N r:62:4:U32 M p:88:0 0 0 #4 { L b:0:0 * n #8 } O P 1 N r:62:36:U32 M p:92:0 0 0 #128 { L b:0:0 * n #4 } O
GfxWorldDpvsDynamic T 63 S { L p:0:0 #48 } P 1 N * r:63:0:U32 r:65:264:I32 M p:16:0 0 0 #4 { L b:0:0 * n #4 } O P 1 N * r:63:4:U32 r:65:264:I32 M p:20:0 0 0 #4 { L b:0:0 * n #4 } O P 1 N * #32 r:63:0:U32 M p:24:0 0 0 #16 { L b:0:0 n } O P 1 N * #32 r:63:0:U32 M p:28:0 0 0 #16 { L b:0:0 n } O P 1 N * #32 r:63:0:U32 M p:32:0 0 0 #16 { L b:0:0 n } O P 1 N * #32 r:63:4:U32 M p:36:0 0 0 #16 { L b:0:0 n } O P 1 N * #32 r:63:4:U32 M p:40:0 0 0 #16 { L b:0:0 n } O P 1 N * #32 r:63:4:U32 M p:44:0 0 0 #16 { L b:0:0 n } O
GfxWaterBuffer T 64 S { L p:0:0 #8 } N / r:64:0:U32 #16 M p:4:0 0 0 #4 { L b:0:0 * n #16 }
GfxWorld T 65 S { L p:0:0 #800 } P 4 X p:0:0 X p:4:0 N r:65:16:I32 M p:20:0 0 0 #2 { L b:0:0 * n #2 } N r:65:32:I32 M p:36:0 0 0 #4 { L b:0:0 * n #4 } A 31 1 4 p:40:0 X p:48:0 N #1 M p:216:0 0 0 #4 { L b:0:0 * n #64 F { C 48 b:0:64 0 } } N r:65:244:U32 M p:248:0 0 0 #4 { L b:0:0 * n #16 F { C 49 b:0:16 0 } } P 1 N r:65:244:U32 M p:252:0 0 0 #4 { L b:0:0 * n #4 } O N r:65:256:U32 M p:260:0 0 0 #4 { L b:0:0 * n #32 } C 61 p:264:0 0 N r:65:264:I32 M p:284:0 0 0 #4 { L b:0:0 * n #56 F { C 52 b:0:56 0 } } N r:65:288:I32 M p:292:0 0 0 #4 { L b:0:0 * n #8 F { C 53 b:0:8 0 } } C 60 p:296:0 0 P 1 N r:65:288:I32 M p:352:0 0 0 #4 { L b:0:0 * n #4 } O P 1 N r:65:288:I32 M p:356:0 0 0 #4 { L b:0:0 * n #4 } O N r:65:360:I32 M p:364:0 0 0 #4 { L b:0:0 * n #56 } N r:65:396:I32 M p:400:0 0 0 #4 { L b:0:0 * n #8 F { C 54 b:0:8 0 } } N r:65:52:U32 M p:56:0 0 0 #4 { L b:0:0 * n #44 } N r:65:64:U32 M p:68:0 0 0 #1 { L b:0:0 n } A 23 1 4 p:408:0 A 23 1 4 p:412:0 A 31 1 4 p:564:0 P 1 N * r:65:264:I32 / + r:65:264:I32 #31 #32 M p:568:0 0 0 #4 { L b:0:0 * n #4 } O P 1 N r:65:712:U32 M p:572:0 0 0 #4 { L b:0:0 * n #6 } O P 1 N r:65:716:U32 M p:576:0 0 0 #4 { L b:0:0 * n #4 } O P 1 N * - - r:65:236:U32 r:65:232:U32 #1 #8192 M p:580:0 0 0 #4 { L b:0:0 * n #4 } O P 1 N * r:65:712:U32 - - r:65:236:U32 r:65:232:U32 #1 M p:584:0 0 0 #4 { L b:0:0 * n #4 } O P 1 N * r:65:716:U32 - - r:65:236:U32 r:65:232:U32 #1 M p:588:0 0 0 #4 { L b:0:0 * n #4 } O P 1 N r:65:712:U32 M p:592:0 0 0 #1 { L b:0:0 * n #1 } O N r:65:236:U32 M p:596:0 0 0 #4 { L b:0:0 * n #12 F { C 55 b:0:12 0 } } N r:65:236:U32 M p:600:0 0 0 #4 { L b:0:0 * n #8 F { C 57 b:0:8 0 } } C 62 p:604:0 0 C 63 p:704:0 0 N r:65:752:U32 M p:756:0 0 0 #4 { L b:0:0 * n #24 } N r:65:760:U32 M p:764:0 0 0 #4 { L b:0:0 * n #12 } N r:65:768:U32 M p:772:0 0 0 #4 { L b:0:0 * n #4 } N #2 F { C 64 p:780:8 0 } A 23 1 4 p:796:0 O
cStaticModel_s T 66 S { L p:0:0 #80 } A 20 1 4 p:4:0
cNode_t T 67 S { L p:0:0 #8 } N #1 M p:0:0 0 0 #4 { L b:0:0 #20 }
cLeafBrushNode_s T 68 S { L p:0:0 #20 } I > r:68:2:I16 #0 { N r:68:2:I16 M p:8:0 0 0 #2 { L b:0:0 * n #2 } } { }
CollisionPartition T 69 S { L p:0:0 #20 } N #1 M p:16:0 0 0 #4 { L b:0:0 * n #28 }
cbrush_t T 70 S { L p:0:0 #80 } N #1 M p:32:0 0 0 #4 { L b:0:0 * n #12 F { C 12 b:0:12 0 } } N #1 M p:48:0 0 0 #1 { L b:0:0 * n #1 } N #1 M p:76:0 0 0 #4 { L b:0:0 * n #12 }
XModelPiece T 71 S { L p:0:0 #16 } A 20 1 4 p:0:0
XModelPieces T 72 S { L p:0:0 #12 } X p:0:0 N r:72:4:I32 M p:8:0 0 0 #4 { L b:0:0 * n #16 F { C 71 b:0:16 0 } }
DynEntityDef T 73 S { L p:0:0 #84 } A 20 1 4 p:32:0 A 79 1 4 p:40:0 N #1 M p:44:0 0 0 #4 { L b:0:0 * n #12 F { C 72 b:0:12 0 } } A 0 1 4 p:48:0
clipMap_t T 74 S { L p:0:0 #332 } P 4 X p:0:0 N r:74:8:I32 M p:12:0 0 0 #4 { L b:0:0 * n #20 } N r:74:16:U32 M p:20:0 0 0 #4 { L b:0:0 * n #80 F { C 66 b:0:80 0 } } N r:74:24:U32 M p:28:0 0 0 #4 { L b:0:0 * n #72 } N r:74:32:U32 M p:36:0 0 0 #4 { L b:0:0 * n #12 F { C 12 b:0:12 0 } } N r:74:40:U32 M p:44:0 0 0 #1 { L b:0:0 * n #1 } N r:74:48:U32 M p:52:0 0 0 #4 { L b:0:0 * n #8 F { C 67 b:0:8 0 } } N r:74:56:U32 M p:60:0 0 0 #4 { L b:0:0 * n #44 } N r:74:72:U32 M p:76:0 0 0 #2 { L b:0:0 * n #2 } N r:74:64:U32 M p:68:0 0 0 #4 { L b:0:0 * n #20 F { C 68 b:0:20 0 } } N r:74:80:U32 M p:84:0 0 0 #4 { L b:0:0 * n #4 } N r:74:88:U32 M p:92:0 0 0 #4 { L b:0:0 * n #12 } N r:74:96:U32 M p:100:0 0 0 #4 { L b:0:0 * n #12 } N r:74:104:U32 M p:108:0 0 0 #2 { L b:0:0 * n #2 } N * #3 r:74:112:I32 M p:116:0 0 0 #2 { L b:0:0 * n #2 } N * / + * #3 r:74:112:I32 #31 #32 #4 M p:120:0 0 0 #1 { L b:0:0 * n #1 } N r:74:124:I32 M p:128:0 0 0 #4 { L b:0:0 * n #28 } N r:74:132:I32 M p:136:0 0 0 #4 { L b:0:0 * n #20 F { C 69 b:0:20 0 } } N r:74:140:I32 M p:144:0 0 0 #16 { L b:0:0 * n #32 } N r:74:148:U32 M p:152:0 0 0 #4 { L b:0:0 * n #72 } N r:74:156:U16 M p:160:0 0 0 #16 { L b:0:0 * n #80 F { C 70 b:0:80 0 } } N * r:74:164:I32 r:74:168:I32 M p:172:0 0 0 #1 { L b:0:0 * n #1 } A 46 1 4 p:180:0 N #1 M p:184:0 0 0 #16 { L b:0:0 * n #80 F { C 70 b:0:80 0 } } N r:74:262:U16 M p:272:0 0 0 #4 { L b:0:0 * n #84 F { C 73 b:0:84 0 } } N r:74:264:U16 M p:276:0 0 0 #4 { L b:0:0 * n #84 F { C 73 b:0:84 0 } } P 1 N r:74:262:U16 M p:280:0 0 0 #4 { L b:0:0 * n #32 } O P 1 N r:74:264:U16 M p:284:0 0 0 #4 { L b:0:0 * n #32 } O P 1 N r:74:262:U16 M p:288:0 0 0 #4 { L b:0:0 * n #16 } O P 1 N r:74:264:U16 M p:292:0 0 0 #4 { L b:0:0 * n #16 } O P 1 N r:74:266:U16 M p:296:0 0 0 #4 { L b:0:0 * n #8 } O P 1 N r:74:268:U16 M p:300:0 0 0 #4 { L b:0:0 * n #8 } O P 1 N r:74:262:U16 M p:304:0 0 0 #4 { L b:0:0 * n #32 } O P 1 N r:74:264:U16 M p:308:0 0 0 #4 { L b:0:0 * n #32 } O P 1 N r:74:266:U16 M p:312:0 0 0 #4 { L b:0:0 * n #32 } O P 1 N r:74:268:U16 M p:316:0 0 0 #4 { L b:0:0 * n #32 } O N r:74:320:I32 M p:324:0 0 0 #4 { L b:0:0 * n #152 F { C 1 b:0:152 0 } } O
FxElemVisuals T 75 S { L p:0:0 #4 } I == r:78:180:I8 #6 { A 20 1 4 p:0:0 } { I || == r:78:180:I8 #9 == r:78:180:I8 #11 { X p:0:0 } { I < r:78:180:I8 #6 { A 23 1 4 p:0:0 } { } } }
FxElemMarkVisuals T 76 S { L p:0:0 #8 } A 23 1 4 p:0:0 A 23 1 4 p:4:0
FxTrailDef T 77 S { L p:0:0 #28 } N r:77:12:I32 M p:16:0 0 0 #4 { L b:0:0 * n #20 } N r:77:20:I32 M p:24:0 0 0 #2 { L b:0:0 * n #2 }
FxElemDef T 78 S { L p:0:0 #256 } N + r:78:182:I8 #1 M p:184:0 0 0 #4 { L b:0:0 * n #96 } N + r:78:183:I8 #1 M p:188:0 0 0 #4 { L b:0:0 * n #48 } I == r:78:180:I8 #10 { N r:78:181:U8 M p:192:0 0 0 #4 { L b:0:0 * n #8 F { C 76 b:0:8 0 } } } { I > r:78:181:U8 #1 { N r:78:181:U8 M p:192:0 0 0 #4 { L b:0:0 * n #4 F { C 75 b:0:4 0 } } } { C 75 p:192:0 0 } } X p:220:0 X p:224:0 X p:228:0 N #1 M p:248:0 0 0 #4 { L b:0:0 * n #28 F { C 77 b:0:28 0 } }
FxEffectDef T 79 S { L p:0:0 #36 } P 4 X p:0:0 N + + r:79:24:I32 r:79:16:I32 r:79:20:I32 M p:32:0 0 0 #4 { L b:0:0 * n #256 F { C 78 b:0:256 0 } } O
FxImpactEntry T 80 S { L p:0:0 #140 } N #35 F { A 79 1 4 p:0:4 }
FxImpactTable T 81 S { L p:0:0 #8 } P 4 X p:0:0 N #16 M p:4:0 0 0 #4 { L b:0:0 * n #140 F { C 80 b:0:140 0 } } O
LocalizeEntry T 82 S { L p:0:0 #8 } P 4 X p:0:0 X p:4:0 O
Font_s T 83 S { L p:0:0 #24 } P 4 X p:0:0 A 23 1 4 p:12:0 A 23 1 4 p:16:0 N r:83:8:I32 M p:20:0 0 0 #4 { L b:0:0 * n #24 } O
RawFile T 84 S { L p:0:0 #12 } P 4 X p:0:0 N + r:84:4:I32 #1 M p:8:0 0 0 #1 { L b:0:0 * n #1 } O
StringTable T 85 S { L p:0:0 #16 } X p:0:0 N * r:85:4:I32 r:85:8:I32 M p:12:0 0 0 #4 { L b:0:0 * n #4 F { X b:0:4 } }
PackIndex T 86 S { L p:0:0 #28 } P 4 X p:0:0 N r:86:12:U32 M p:24:0 0 0 #4 { L b:0:0 * n #12 } O
windowDef_t T 87 S { L p:0:0 #156 } X p:0:0 X p:52:0 A 23 1 4 p:152:0
ItemKeyHandler T 88 S { L p:0:0 #12 } X p:4:0 N #1 M p:8:0 0 0 #4 { C 88 b:0:0 1 }
expressionEntry T 89 S { L p:0:0 #12 } I && == r:89:0:I32 #1 == r:89:4:I32 #2 { X p:8:0 } { }
statement_s T 90 S { L p:0:0 #8 } N r:90:0:I32 M p:4:0 0 0 #4 { L b:0:0 * n #4 F { E b:0:4 0 #4 { C 89 e:0:0 1 } } }
listBoxDef_s T 91 S { L p:0:0 #364 } X p:288:0 A 23 1 4 p:352:0 A 23 1 4 p:356:0 A 23 1 4 p:360:0
multiDef_s T 92 S { L p:0:0 #392 } Y p:0:0 #32 Y p:128:0 #32
itemDefData_t T 93 S { L p:0:0 #4 } I == r:94:180:I32 #6 { N #1 M p:0:0 0 0 #4 { L b:0:0 #364 C 91 b:0:0 0 } } { I || || || || || || || || == r:94:180:I32 #0 == r:94:180:I32 #4 == r:94:180:I32 #9 == r:94:180:I32 #10 == r:94:180:I32 #11 == r:94:180:I32 #14 == r:94:180:I32 #16 == r:94:180:I32 #17 == r:94:180:I32 #18 { N #1 M p:0:0 0 0 #4 { L b:0:0 #32 } } { I == r:94:180:I32 #12 { N #1 M p:0:0 0 0 #4 { L b:0:0 #392 C 92 b:0:0 0 } } { I == r:94:180:I32 #13 { X p:0:0 } { } } } }
itemDef_s T 94 S { L p:0:0 #376 } C 87 p:0:0 0 X p:224:0 X p:236:0 X p:240:0 X p:244:0 X p:248:0 X p:252:0 X p:256:0 X p:260:0 X p:264:0 X p:268:0 X p:272:0 X p:276:0 N #1 M p:280:0 0 0 #4 { L b:0:0 * n #12 F { C 88 b:0:12 0 } } X p:284:0 A 36 1 4 p:292:0 C 93 p:304:0 0 C 90 p:312:0 0 C 90 p:320:0 0 C 90 p:328:0 0 C 90 p:336:0 0 C 90 p:344:0 0 C 90 p:352:0 0 C 90 p:360:0 0 C 90 p:368:0 0
menuDef_t T 95 S { L p:0:0 #288 } P 4 C 87 p:0:0 0 X p:156:0 X p:196:0 X p:200:0 X p:204:0 X p:208:0 N #1 M p:212:0 0 0 #4 { L b:0:0 * n #12 F { C 88 b:0:12 0 } } C 90 p:216:0 0 X p:224:0 X p:228:0 C 90 p:268:0 0 C 90 p:276:0 0 N r:95:164:I32 M p:284:0 0 0 #4 { L b:0:0 * n #4 F { E b:0:4 0 #4 { C 94 e:0:0 1 } } } O
MenuList T 96 S { L p:0:0 #12 } P 4 X p:0:0 N r:96:4:I32 M p:8:0 0 0 #4 { L b:0:0 * n #4 F { A 95 1 4 b:0:4 } } O
FlameTable T 97 S { L p:0:0 #476 } X p:424:0 A 23 1 4 p:428:0 A 23 1 4 p:432:0 A 23 1 4 p:436:0 A 23 1 4 p:440:0 A 23 1 4 p:444:0 A 23 1 4 p:448:0 A 23 1 4 p:452:0 A 23 1 4 p:456:0 C 3 p:460:0 0 C 3 p:464:0 0 C 3 p:468:0 0 C 3 p:472:0 0
WeaponDef T 98 S { L p:0:0 #2476 } P 4 X p:0:0 X p:4:0 X p:8:0 N #16 F { A 20 1 4 p:12:4 } A 20 1 4 p:76:0 Y p:80:0 #35 X p:220:0 A 79 1 4 p:380:0 A 79 1 4 p:384:0 C 3 p:388:0 0 C 3 p:392:0 0 C 3 p:396:0 0 C 3 p:400:0 0 C 3 p:404:0 0 C 3 p:408:0 0 C 3 p:412:0 0 C 3 p:416:0 0 C 3 p:420:0 0 C 3 p:424:0 0 C 3 p:428:0 0 C 3 p:432:0 0 C 3 p:436:0 0 C 3 p:440:0 0 C 3 p:444:0 0 C 3 p:448:0 0 C 3 p:452:0 0 C 3 p:456:0 0 C 3 p:460:0 0 C 3 p:464:0 0 C 3 p:468:0 0 C 3 p:472:0 0 C 3 p:476:0 0 C 3 p:480:0 0 C 3 p:484:0 0 C 3 p:488:0 0 C 3 p:492:0 0 C 3 p:496:0 0 C 3 p:500:0 0 C 3 p:504:0 0 C 3 p:508:0 0 C 3 p:512:0 0 C 3 p:516:0 0 C 3 p:520:0 0 C 3 p:524:0 0 C 3 p:528:0 0 C 3 p:532:0 0 C 3 p:536:0 0 C 3 p:540:0 0 C 3 p:544:0 0 C 3 p:548:0 0 C 3 p:552:0 0 C 3 p:556:0 0 C 3 p:560:0 0 C 3 p:564:0 0 C 3 p:568:0 0 C 3 p:572:0 0 C 3 p:576:0 0 C 3 p:580:0 0 C 3 p:584:0 0 C 3 p:588:0 0 C 3 p:592:0 0 C 3 p:596:0 0 C 3 p:600:0 0 C 3 p:604:0 0 C 3 p:608:0 0 C 3 p:612:0 0 C 3 p:616:0 0 C 3 p:620:0 0 N #31 M p:624:0 0 0 #4 { L b:0:0 * n #4 F { C 3 b:0:4 0 } } X p:628:0 X p:632:0 X p:636:0 A 79 1 4 p:652:0 A 79 1 4 p:656:0 A 79 1 4 p:660:0 A 79 1 4 p:664:0 A 23 1 4 p:668:0 A 23 1 4 p:672:0 N #16 F { A 20 1 4 p:900:4 } A 20 1 4 p:964:0 A 20 1 4 p:968:0 A 20 1 4 p:972:0 A 20 1 4 p:976:0 A 20 1 4 p:980:0 A 23 1 4 p:984:0 A 23 1 4 p:992:0 X p:1008:0 X p:1016:0 X p:1040:0 A 23 1 4 p:1308:0 A 23 1 4 p:1312:0 A 23 1 4 p:1552:0 A 23 1 4 p:1564:0 X p:1592:0 A 20 1 4 p:1664:0 A 79 1 4 p:1672:0 A 79 1 4 p:1680:0 C 3 p:1684:0 0 C 3 p:1688:0 0 C 3 p:1692:0 0 C 3 p:1696:0 0 A 79 1 4 p:1980:0 A 79 1 4 p:2008:0 C 3 p:2012:0 0 X p:2176:0 N r:98:2200:I32 M p:2184:0 0 0 #4 { L b:0:0 * n #8 } N r:98:2200:I32 M p:2192:0 0 0 #4 { L b:0:0 * n #8 } X p:2180:0 N r:98:2204:I32 M p:2188:0 0 0 #4 { L b:0:0 * n #8 } N r:98:2204:I32 M p:2196:0 0 0 #4 { L b:0:0 * n #8 } X p:2288:0 X p:2292:0 X p:2312:0 X p:2428:0 X p:2432:0 X p:2452:0 X p:2456:0 N #1 M p:2460:0 0 0 #4 { L b:0:0 * n #476 F { C 97 b:0:476 0 } } N #1 M p:2464:0 0 0 #4 { L b:0:0 * n #476 F { C 97 b:0:476 0 } } A 79 1 4 p:2468:0 A 79 1 4 p:2472:0 O
""";
}
