// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using UnityEngine;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>Shader property ids of the renderer and the sorter, looked up once (a name is hashed on every call otherwise).</summary>
    internal static class SplatShaderIds
    {
        internal static readonly int _Axis = Shader.PropertyToID("_Axis");
        internal static readonly int _BinGroups = Shader.PropertyToID("_BinGroups");
        internal static readonly int _Bins = Shader.PropertyToID("_Bins");
        internal static readonly int _Block = Shader.PropertyToID("_Block");
        internal static readonly int _BlockHist = Shader.PropertyToID("_BlockHist");
        internal static readonly int _CamInData = Shader.PropertyToID("_CamInData");
        internal static readonly int _CamInDataB = Shader.PropertyToID("_CamInDataB");
        internal static readonly int _ClusterBounds = Shader.PropertyToID("_ClusterBounds");
        internal static readonly int _ClusterCount = Shader.PropertyToID("_ClusterCount");
        internal static readonly int _ClusterFlags = Shader.PropertyToID("_ClusterFlags");
        internal static readonly int _ClusterGroupEnd = Shader.PropertyToID("_ClusterGroupEnd");
        internal static readonly int _ClusterList = Shader.PropertyToID("_ClusterList");
        internal static readonly int _ClusterListOut = Shader.PropertyToID("_ClusterListOut");
        internal static readonly int _ClusterStart = Shader.PropertyToID("_ClusterStart");
        internal static readonly int _Count = Shader.PropertyToID("_Count");
        internal static readonly int _CountFromBuffer = Shader.PropertyToID("_CountFromBuffer");
        internal static readonly int _Cull = Shader.PropertyToID("_Cull");
        internal static readonly int _CullA = Shader.PropertyToID("_CullA");
        internal static readonly int _CullB = Shader.PropertyToID("_CullB");
        internal static readonly int _CullEyes = Shader.PropertyToID("_CullEyes");
        internal static readonly int _DataWidth = Shader.PropertyToID("_DataWidth");
        internal static readonly int _DigitTotals = Shader.PropertyToID("_DigitTotals");
        internal static readonly int _DrawArgs = Shader.PropertyToID("_DrawArgs");
        internal static readonly int _End = Shader.PropertyToID("_End");
        internal static readonly int _Eyes = Shader.PropertyToID("_Eyes");
        internal static readonly int _First = Shader.PropertyToID("_First");
        internal static readonly int _Group = Shader.PropertyToID("_Group");
        internal static readonly int _GroupSums = Shader.PropertyToID("_GroupSums");
        internal static readonly int _KeepKeys = Shader.PropertyToID("_KeepKeys");
        internal static readonly int _KeptBits = Shader.PropertyToID("_KeptBits");
        internal static readonly int _KeyNearBits = Shader.PropertyToID("_KeyNearBits");
        internal static readonly int _KeyScale = Shader.PropertyToID("_KeyScale");
        internal static readonly int _KeyTop = Shader.PropertyToID("_KeyTop");
        internal static readonly int _KeysA = Shader.PropertyToID("_KeysA");
        internal static readonly int _KeysB = Shader.PropertyToID("_KeysB");
        internal static readonly int _LargeArea = Shader.PropertyToID("_LargeArea");
        internal static readonly int _Layout = Shader.PropertyToID("_Layout");
        internal static readonly int _ListArgs = Shader.PropertyToID("_ListArgs");
        internal static readonly int _ListGroups = Shader.PropertyToID("_ListGroups");
        internal static readonly int _ListInfo = Shader.PropertyToID("_ListInfo");
        internal static readonly int _ListInfoIn = Shader.PropertyToID("_ListInfoIn");
        internal static readonly int _NumBlocks = Shader.PropertyToID("_NumBlocks");
        internal static readonly int _NumGroups = Shader.PropertyToID("_NumGroups");
        internal static readonly int _Order = Shader.PropertyToID("_Order");
        internal static readonly int _OrderOut = Shader.PropertyToID("_OrderOut");
        internal static readonly int _Padded = Shader.PropertyToID("_Padded");
        internal static readonly int _Params = Shader.PropertyToID("_Params");
        internal static readonly int _Positions = Shader.PropertyToID("_Positions");
        internal static readonly int _Proj = Shader.PropertyToID("_Proj");
        internal static readonly int _ProjB = Shader.PropertyToID("_ProjB");
        internal static readonly int _Reveal = Shader.PropertyToID("_Reveal");
        internal static readonly int _RevealB = Shader.PropertyToID("_RevealB");
        internal static readonly int _RowThreads = Shader.PropertyToID("_RowThreads");
        internal static readonly int _Screen = Shader.PropertyToID("_Screen");
        internal static readonly int _ShBase = Shader.PropertyToID("_ShBase");
        internal static readonly int _ShPageRows = Shader.PropertyToID("_ShPageRows");
        internal static readonly int _Shift = Shader.PropertyToID("_Shift");
        internal static readonly int _SortArgsOut = Shader.PropertyToID("_SortArgsOut");
        internal static readonly int _SortClusterList = Shader.PropertyToID("_SortClusterList");
        internal static readonly int _SortCount = Shader.PropertyToID("_SortCount");
        internal static readonly int _SortCountOut = Shader.PropertyToID("_SortCountOut");
        internal static readonly int _SplatAntialias = Shader.PropertyToID("_SplatAntialias");
        internal static readonly int _SplatColors = Shader.PropertyToID("_SplatColors");
        internal static readonly int _SplatCutoff = Shader.PropertyToID("_SplatCutoff");
        internal static readonly int _SplatDebug = Shader.PropertyToID("_SplatDebug");
        internal static readonly int _SplatDiscard = Shader.PropertyToID("_SplatDiscard");
        internal static readonly int _SplatGroupEnd = Shader.PropertyToID("_SplatGroupEnd");
        internal static readonly int _SplatGroupShBase = Shader.PropertyToID("_SplatGroupShBase");
        internal static readonly int _SplatGroupShBaseHi = Shader.PropertyToID("_SplatGroupShBaseHi");
        internal static readonly int _SplatLayout = Shader.PropertyToID("_SplatLayout");
        internal static readonly int _SplatMaxExtent = Shader.PropertyToID("_SplatMaxExtent");
        internal static readonly int _SplatOrder = Shader.PropertyToID("_SplatOrder");
        internal static readonly int _SplatParams = Shader.PropertyToID("_SplatParams");
        internal static readonly int _SplatPositions = Shader.PropertyToID("_SplatPositions");
        internal static readonly int _SplatReveal = Shader.PropertyToID("_SplatReveal");
        internal static readonly int _SplatRevealB = Shader.PropertyToID("_SplatRevealB");
        internal static readonly int _SplatRotations = Shader.PropertyToID("_SplatRotations");
        internal static readonly int _SplatScales = Shader.PropertyToID("_SplatScales");
        internal static readonly int _SplatScreen = Shader.PropertyToID("_SplatScreen");
        internal static readonly int _SplatSh = Shader.PropertyToID("_SplatSh");
        internal static readonly int _SplatToWorld = Shader.PropertyToID("_SplatToWorld");
        internal static readonly int _StageSize = Shader.PropertyToID("_StageSize");
        internal static readonly int _StepSize = Shader.PropertyToID("_StepSize");
        internal static readonly int _ValsA = Shader.PropertyToID("_ValsA");
        internal static readonly int _ValsB = Shader.PropertyToID("_ValsB");
        internal static readonly int _VertsPerSplat = Shader.PropertyToID("_VertsPerSplat");
        internal static readonly int _View = Shader.PropertyToID("_View");
        internal static readonly int _ViewPart1 = Shader.PropertyToID("_ViewPart1");
        internal static readonly int _ViewPart2 = Shader.PropertyToID("_ViewPart2");
        internal static readonly int _ViewPart3 = Shader.PropertyToID("_ViewPart3");
        internal static readonly int _ViewPartBits = Shader.PropertyToID("_ViewPartBits");
        internal static readonly int _View3 = Shader.PropertyToID("_View3");
        internal static readonly int _View3B = Shader.PropertyToID("_View3B");
        internal static readonly int _ViewOffset = Shader.PropertyToID("_ViewOffset");
        internal static readonly int _Visible = Shader.PropertyToID("_Visible");
        internal static readonly int _WorldToSplat = Shader.PropertyToID("_WorldToSplat");
        internal static readonly int _WriteKeys = Shader.PropertyToID("_WriteKeys");
    }
}
