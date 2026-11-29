using System.ComponentModel;
using System.Globalization;
using GOHShaderModdingSupportLauncher.Properties;

namespace GOHShaderModdingSupportLauncher;

/// <summary>Provides live resource bindings for the AXAML controls.</summary>
public sealed class LocalizedStrings : INotifyPropertyChanged
{
    public static LocalizedStrings Instance { get; } = new();

    private static readonly string[] ResourcePropertyNames =
    [
        nameof(Tab_ModSubscriptionsBeta),
        nameof(Tab_WorkshopPublishing),
        nameof(L_DonationBanner),
        nameof(D_ViewSupport),
        nameof(D_Title),
        nameof(D_Message),
        nameof(D_MessageMore),
        nameof(D_AlipayExpand),
        nameof(S_HideDonationBanner),
        nameof(D_Thanks),
        nameof(D_KoFi),
        nameof(D_MianBaoDuo),
        nameof(D_Alipay),
        nameof(D_AlipayHint),
        nameof(D_OpenSidebar),
        nameof(D_CloseSidebar),
        nameof(MI_Features),
        nameof(MI_FeatureHint),
        nameof(MI_Source),
        nameof(M_ViewSubscription),
        nameof(M_OpenRemotePage),
        nameof(MP_Title),
        nameof(MP_Expand),
        nameof(MP_Collapse),
        nameof(MP_Previous),
        nameof(MP_Next),
        nameof(MP_Documents),
        nameof(MP_PreviousDocument),
        nameof(MP_NextDocument),
        nameof(MA_Title),
        nameof(MA_EditAlias),
        nameof(MA_OriginalName),
        nameof(MA_Alias),
        nameof(MA_Search),
        nameof(MA_Save),
        nameof(MA_Delete),
        nameof(MA_Clear),
        nameof(MA_Cancel),
        nameof(MA_Hint),
        nameof(MA_Empty),
        nameof(MA_InvalidRule),
        nameof(MA_InvalidFile),
        nameof(MA_LoadError),
        nameof(MA_SaveError),
        nameof(MA_EnableItemMapping),
        nameof(MA_RuleType),
        nameof(MA_Target),
        nameof(MA_KindField),
        nameof(MA_KindItem),
        nameof(MA_WorkshopSearch),
        nameof(MA_WorkshopSelect),
        nameof(MA_ItemUrl),
        nameof(MA_ResolveItem),
        nameof(MA_SampleName),
        nameof(P_Presets), 
        nameof(P_Save), 
        nameof(P_Overwrite), 
        nameof(P_Load), 
        nameof(P_Rename), 
        nameof(P_Delete),
        nameof(A_BugReport),
        nameof(A_CheckUpdate),
        nameof(A_LinkGithub),
        nameof(A_LinkWorkshop),
        nameof(A_Tip),
        nameof(C_Console),
        nameof(C_EnableEnvMaps),
        nameof(C_Path),
        nameof(C_Tab_MtlConvert),
        nameof(C_Tab_TextureExtInj),
        nameof(C_Tab_TextureRemap),
        nameof(C_ViewPath),
        nameof(L_AutoFix),
        nameof(L_DX101),
        nameof(L_Editor),
        nameof(L_FileReplace),
        nameof(L_Main),
        nameof(L_Method),
        nameof(L_ModInfo),
        nameof(L_RunAsAdmin),
        nameof(L_Safe),
        nameof(M_CollectCache),
        nameof(M_Available),
        nameof(M_Loaded),
        nameof(M_GridName),
        nameof(M_GridShader),
        nameof(M_GridType),
        nameof(M_Load),
        nameof(M_LoadCache),
        nameof(M_OpenFolder),
        nameof(M_Refresh),
        nameof(M_Search),
        nameof(M_SelectedMod),
        nameof(M_Unload),
        nameof(S_AfterGame),
        nameof(S_AutoLoadCache),
        nameof(S_BeforeLaunch),
        nameof(S_Browse),
        nameof(S_Clear),
        nameof(S_CompileWarning),
        nameof(S_ProfileAccount),
        nameof(S_GameConfigPath),
        nameof(S_GameExit),
        nameof(S_GamePath),
        nameof(S_General),
        nameof(S_Network),
        nameof(S_Proxy),
        nameof(S_ProxySystem),
        nameof(S_ProxyDirect),
        nameof(S_ProxyCustom),
        nameof(S_ProxyAddress),
        nameof(S_ProxyRestart),
        nameof(S_ProxyInvalid),
        nameof(S_AccelerateUpdates),
        nameof(S_LockModList),
        nameof(S_PathConfirm),
        nameof(S_PathsRequired),
        nameof(S_RefreshCache),
        nameof(S_RememberWindowPlacement),
        nameof(S_Restore),
        nameof(Tab_About),
        nameof(Tab_Converter),
        nameof(Tab_Launcher),
        nameof(Tab_ModManager),
        nameof(Tab_ModSubscriptions),
        nameof(Tab_Settings),
        nameof(Tab_Tools),
        nameof(Title),
        nameof(U_ClearAllCache),
        nameof(U_ClearModSubscriptionCache),
        nameof(U_OpenCacheFolder),
        nameof(U_OpenLauncherConfig),
        nameof(U_OpenLauncherConfigFolder),
        nameof(U_OpenLauncherLog),
        nameof(U_ResetLauncher),
        nameof(U_OpenLogFolder),
        nameof(U_OpenProfileFolder),
        nameof(U_OpenWorkshopModFolder),
        nameof(U_MultiplayerSyncDiagnostics),
        nameof(U_Restore),
        nameof(U_Tab_Game),
        nameof(A_CommunityTitle),
        nameof(A_PageTitle),
        nameof(L_AutoFixDesc),
        nameof(L_DismissBanner),
        nameof(L_ModInfoDesc),
        nameof(L_MoreActions),
        nameof(L_OptionsTitle),
        nameof(L_PageTitle),
        nameof(L_RunAsAdminDesc),
        nameof(L_SafeDesc),
        nameof(L_SummaryShaderActive),
        nameof(L_SummaryTitle),
        nameof(Nav_Language),
        nameof(M_ClearSearch),
        nameof(M_DoubleClickHint),
        nameof(M_DragOrderHint),
        nameof(M_DragHandleTip),
        nameof(M_MoveUp),
        nameof(M_MoveDown),
        nameof(P_MoreActions),
        nameof(S_PageSubtitle),
        nameof(S_SectionPaths),
        nameof(S_ProfileAccountDesc),
        nameof(S_LanguageDesc),
        nameof(S_SectionLaunchBehavior),
        nameof(S_AutoLoadCacheDesc),
        nameof(S_RefreshCacheDesc),
        nameof(S_RestoreDesc),
        nameof(S_ClearDesc),
        nameof(S_GameExitDesc),
        nameof(S_CompileWarningDesc),
        nameof(S_LockModListDesc),
        nameof(S_PathConfirmDesc),
        nameof(S_ProxyDesc),
        nameof(S_ProxySavedRestart),
        nameof(S_AccelerateUpdatesDesc),
        nameof(S_SectionInterface),
        nameof(S_RememberWindowPlacementDesc),
        nameof(S_HideDonationBannerDesc),
        nameof(MA_Subtitle),
        nameof(MA_EnableItemMappingDesc),
        nameof(U_PageSubtitle),
        nameof(U_GroupQuickOpen),
        nameof(U_GroupMaintenance),
        nameof(U_GroupDanger),
        nameof(U_ClearModSubscriptionCacheDesc),
        nameof(U_ResetLauncherDesc),
        nameof(U_MultiplayerSyncDiagnosticsDesc),
        nameof(U_ClearAllCacheDesc),
        nameof(U_RestoreDesc),
        nameof(C_PageSubtitle),
        nameof(C_PathPlaceholder),
        nameof(C_ComingSoonTitle),
        nameof(C_ComingSoonDesc),
        nameof(C_EnableEnvMapsDesc),
        nameof(C_BackupWarning),
        nameof(C_ClearConsole)
    ];

    private LocalizedStrings() { }

    public CultureInfo Culture { get; private set; } = CultureInfo.CurrentUICulture;

    private string this[string key] => i18n.ResourceManager.GetString(key, i18n.Culture) ?? key;
    internal string Get(string key) => this[key];

    public string Tab_ModSubscriptionsBeta => this[nameof(Tab_ModSubscriptionsBeta)];
    public string Tab_WorkshopPublishing => this[nameof(Tab_WorkshopPublishing)];
    public string L_DonationBanner => this[nameof(L_DonationBanner)];
    public string D_ViewSupport => this[nameof(D_ViewSupport)];
    public string D_Title => this[nameof(D_Title)];
    public string D_Message => this[nameof(D_Message)];
    public string D_MessageMore => this[nameof(D_MessageMore)];
    public string D_AlipayExpand => this[nameof(D_AlipayExpand)];
    public string S_HideDonationBanner => this[nameof(S_HideDonationBanner)];
    public string D_Thanks => this[nameof(D_Thanks)];
    public string D_KoFi => this[nameof(D_KoFi)];
    public string D_MianBaoDuo => this[nameof(D_MianBaoDuo)];
    public string D_Alipay => this[nameof(D_Alipay)];
    public string D_AlipayHint => this[nameof(D_AlipayHint)];
    public string D_OpenSidebar => this[nameof(D_OpenSidebar)];
    public string D_CloseSidebar => this[nameof(D_CloseSidebar)];

    public string P_Presets => this[nameof(P_Presets)];
    public string MI_Features => this[nameof(MI_Features)];
    public string MI_FeatureHint => string.Join("\n", ModFeatureHintView.FeatureKeys.Select(key =>
        this["MI_" + key] + this["MI_FeatureHint" + key]));
    public string MI_Source => this[nameof(MI_Source)];
    public string M_ViewSubscription => this[nameof(M_ViewSubscription)];
    public string M_OpenRemotePage => this[nameof(M_OpenRemotePage)];
    public string MP_Title => this[nameof(MP_Title)];
    public string MP_Expand => this[nameof(MP_Expand)];
    public string MP_Collapse => this[nameof(MP_Collapse)];
    public string MP_Previous => this[nameof(MP_Previous)];
    public string MP_Next => this[nameof(MP_Next)];
    public string MP_Documents => this[nameof(MP_Documents)];
    public string MP_PreviousDocument => this[nameof(MP_PreviousDocument)];
    public string MP_NextDocument => this[nameof(MP_NextDocument)];
    public string MA_Title => this[nameof(MA_Title)];
    public string MA_EditAlias => this[nameof(MA_EditAlias)];
    public string MA_OriginalName => this[nameof(MA_OriginalName)];
    public string MA_Alias => this[nameof(MA_Alias)];
    public string MA_Search => this[nameof(MA_Search)];
    public string MA_Save => this[nameof(MA_Save)];
    public string MA_Delete => this[nameof(MA_Delete)];
    public string MA_Clear => this[nameof(MA_Clear)];
    public string MA_Cancel => this[nameof(MA_Cancel)];
    public string MA_Hint => this[nameof(MA_Hint)];
    public string MA_Empty => this[nameof(MA_Empty)];
    public string MA_InvalidRule => this[nameof(MA_InvalidRule)];
    public string MA_InvalidFile => this[nameof(MA_InvalidFile)];
    public string MA_LoadError => this[nameof(MA_LoadError)];
    public string MA_SaveError => this[nameof(MA_SaveError)];
    public string MA_EnableItemMapping => this[nameof(MA_EnableItemMapping)];
    public string MA_RuleType => this[nameof(MA_RuleType)];
    public string MA_Target => this[nameof(MA_Target)];
    public string MA_KindField => this[nameof(MA_KindField)];
    public string MA_KindItem => this[nameof(MA_KindItem)];
    public string MA_WorkshopSearch => this[nameof(MA_WorkshopSearch)];
    public string MA_WorkshopSelect => this[nameof(MA_WorkshopSelect)];
    public string MA_ItemUrl => this[nameof(MA_ItemUrl)];
    public string MA_ResolveItem => this[nameof(MA_ResolveItem)];
    public string MA_SampleName => this[nameof(MA_SampleName)];
    public string P_Save => this[nameof(P_Save)];
    public string P_Overwrite => this[nameof(P_Overwrite)];
    public string P_Load => this[nameof(P_Load)];
    public string P_Rename => this[nameof(P_Rename)];
    public string P_Delete => this[nameof(P_Delete)];
    public string A_BugReport => this[nameof(A_BugReport)];
    public string A_CheckUpdate => this[nameof(A_CheckUpdate)];
    public string A_LinkGithub => this[nameof(A_LinkGithub)];
    public string A_LinkWorkshop => this[nameof(A_LinkWorkshop)];
    public string A_Tip => this[nameof(A_Tip)];
    public string C_Console => this[nameof(C_Console)];
    public string C_EnableEnvMaps => this[nameof(C_EnableEnvMaps)];
    public string C_Path => this[nameof(C_Path)];
    public string C_Tab_MtlConvert => this[nameof(C_Tab_MtlConvert)];
    public string C_Tab_TextureExtInj => this[nameof(C_Tab_TextureExtInj)];
    public string C_Tab_TextureRemap => this[nameof(C_Tab_TextureRemap)];
    public string C_ViewPath => this[nameof(C_ViewPath)];
    public string L_AutoFix => this[nameof(L_AutoFix)];
    public string L_DX101 => this[nameof(L_DX101)];
    public string L_Editor => this[nameof(L_Editor)];
    public string L_FileReplace => this[nameof(L_FileReplace)];
    public string L_Main => this[nameof(L_Main)];
    public string L_Method => this[nameof(L_Method)];
    public string L_ModInfo => this[nameof(L_ModInfo)];
    public string L_RunAsAdmin => this[nameof(L_RunAsAdmin)];
    public string L_Safe => this[nameof(L_Safe)];
    public string M_CollectCache => this[nameof(M_CollectCache)];
    public string M_Available => this[nameof(M_Available)];
    public string M_Loaded => this[nameof(M_Loaded)];
    public string M_GridName => this[nameof(M_GridName)];
    public string M_GridShader => this[nameof(M_GridShader)];
    public string M_GridType => this[nameof(M_GridType)];
    public string M_Load => this[nameof(M_Load)];
    public string M_LoadCache => this[nameof(M_LoadCache)];
    public string M_OpenFolder => this[nameof(M_OpenFolder)];
    public string M_Refresh => this[nameof(M_Refresh)];
    public string M_Search => this[nameof(M_Search)];
    public string M_SelectedMod => this[nameof(M_SelectedMod)];
    public string M_Unload => this[nameof(M_Unload)];
    public string S_AfterGame => this[nameof(S_AfterGame)];
    public string S_AutoLoadCache => this[nameof(S_AutoLoadCache)];
    public string S_BeforeLaunch => this[nameof(S_BeforeLaunch)];
    public string S_Browse => this[nameof(S_Browse)];
    public string S_Clear => this[nameof(S_Clear)];
    public string S_CompileWarning => this[nameof(S_CompileWarning)];
    public string S_ProfileAccount => this[nameof(S_ProfileAccount)];
    public string S_GameConfigPath => this[nameof(S_GameConfigPath)];
    public string S_GameExit => this[nameof(S_GameExit)];
    public string S_GamePath => this[nameof(S_GamePath)];
    public string S_General => this[nameof(S_General)];
    public string S_Network => this[nameof(S_Network)];
    public string S_Proxy => this[nameof(S_Proxy)];
    public string S_ProxySystem => this[nameof(S_ProxySystem)];
    public string S_ProxyDirect => this[nameof(S_ProxyDirect)];
    public string S_ProxyCustom => this[nameof(S_ProxyCustom)];
    public string S_ProxyAddress => this[nameof(S_ProxyAddress)];
    public string S_ProxyRestart => this[nameof(S_ProxyRestart)];
    public string S_ProxyInvalid => this[nameof(S_ProxyInvalid)];
    public string S_AccelerateUpdates => this[nameof(S_AccelerateUpdates)];
    public string S_LockModList => this[nameof(S_LockModList)];
    public string S_PathConfirm => this[nameof(S_PathConfirm)];
    public string S_PathsRequired => this[nameof(S_PathsRequired)];
    public string S_RefreshCache => this[nameof(S_RefreshCache)];
    public string S_RememberWindowPlacement => this[nameof(S_RememberWindowPlacement)];
    public string S_Restore => this[nameof(S_Restore)];
    public string Tab_About => this[nameof(Tab_About)];
    public string Tab_Converter => this[nameof(Tab_Converter)];
    public string Tab_Launcher => this[nameof(Tab_Launcher)];
    public string Tab_ModManager => this[nameof(Tab_ModManager)];
    public string Tab_ModSubscriptions => this[nameof(Tab_ModSubscriptions)];
    public string Tab_Settings => this[nameof(Tab_Settings)];
    public string Tab_Tools => this[nameof(Tab_Tools)];
    public string Title => this[nameof(Title)];
    public string U_ClearAllCache => this[nameof(U_ClearAllCache)];
    public string U_ClearModSubscriptionCache => this[nameof(U_ClearModSubscriptionCache)];
    public string U_OpenCacheFolder => this[nameof(U_OpenCacheFolder)];
    public string U_OpenLauncherConfig => this[nameof(U_OpenLauncherConfig)];
    public string U_OpenLauncherConfigFolder => this[nameof(U_OpenLauncherConfigFolder)];
    public string U_OpenLauncherLog => this[nameof(U_OpenLauncherLog)];
    public string U_ResetLauncher => this[nameof(U_ResetLauncher)];
    public string U_OpenLogFolder => this[nameof(U_OpenLogFolder)];
    public string U_OpenProfileFolder => this[nameof(U_OpenProfileFolder)];
    public string U_OpenWorkshopModFolder => this[nameof(U_OpenWorkshopModFolder)];
    public string U_MultiplayerSyncDiagnostics => this[nameof(U_MultiplayerSyncDiagnostics)];
    public string U_Restore => this[nameof(U_Restore)];
    public string U_Tab_Game => this[nameof(U_Tab_Game)];
    public string A_CommunityTitle => this[nameof(A_CommunityTitle)];
    public string A_PageTitle => this[nameof(A_PageTitle)];
    public string L_AutoFixDesc => this[nameof(L_AutoFixDesc)];
    public string L_DismissBanner => this[nameof(L_DismissBanner)];
    public string L_ModInfoDesc => this[nameof(L_ModInfoDesc)];
    public string L_MoreActions => this[nameof(L_MoreActions)];
    public string L_OptionsTitle => this[nameof(L_OptionsTitle)];
    public string L_PageTitle => this[nameof(L_PageTitle)];
    public string L_RunAsAdminDesc => this[nameof(L_RunAsAdminDesc)];
    public string L_SafeDesc => this[nameof(L_SafeDesc)];
    public string L_SummaryShaderActive => this[nameof(L_SummaryShaderActive)];
    public string L_SummaryTitle => this[nameof(L_SummaryTitle)];
    public string Nav_Language => this[nameof(Nav_Language)];
    public string M_ClearSearch => this[nameof(M_ClearSearch)];
    public string M_DoubleClickHint => this[nameof(M_DoubleClickHint)];
    public string M_DragOrderHint => this[nameof(M_DragOrderHint)];
    public string M_DragHandleTip => this[nameof(M_DragHandleTip)];
    public string M_MoveUp => this[nameof(M_MoveUp)];
    public string M_MoveDown => this[nameof(M_MoveDown)];
    public string P_MoreActions => this[nameof(P_MoreActions)];
    public string S_PageSubtitle => this[nameof(S_PageSubtitle)];
    public string S_SectionPaths => this[nameof(S_SectionPaths)];
    public string S_ProfileAccountDesc => this[nameof(S_ProfileAccountDesc)];
    public string S_LanguageDesc => this[nameof(S_LanguageDesc)];
    public string S_SectionLaunchBehavior => this[nameof(S_SectionLaunchBehavior)];
    public string S_AutoLoadCacheDesc => this[nameof(S_AutoLoadCacheDesc)];
    public string S_RefreshCacheDesc => this[nameof(S_RefreshCacheDesc)];
    public string S_RestoreDesc => this[nameof(S_RestoreDesc)];
    public string S_ClearDesc => this[nameof(S_ClearDesc)];
    public string S_GameExitDesc => this[nameof(S_GameExitDesc)];
    public string S_CompileWarningDesc => this[nameof(S_CompileWarningDesc)];
    public string S_LockModListDesc => this[nameof(S_LockModListDesc)];
    public string S_PathConfirmDesc => this[nameof(S_PathConfirmDesc)];
    public string S_ProxyDesc => this[nameof(S_ProxyDesc)];
    public string S_ProxySavedRestart => this[nameof(S_ProxySavedRestart)];
    public string S_AccelerateUpdatesDesc => this[nameof(S_AccelerateUpdatesDesc)];
    public string S_SectionInterface => this[nameof(S_SectionInterface)];
    public string S_RememberWindowPlacementDesc => this[nameof(S_RememberWindowPlacementDesc)];
    public string S_HideDonationBannerDesc => this[nameof(S_HideDonationBannerDesc)];
    public string MA_Subtitle => this[nameof(MA_Subtitle)];
    public string MA_EnableItemMappingDesc => this[nameof(MA_EnableItemMappingDesc)];
    public string U_PageSubtitle => this[nameof(U_PageSubtitle)];
    public string U_GroupQuickOpen => this[nameof(U_GroupQuickOpen)];
    public string U_GroupMaintenance => this[nameof(U_GroupMaintenance)];
    public string U_GroupDanger => this[nameof(U_GroupDanger)];
    public string U_ClearModSubscriptionCacheDesc => this[nameof(U_ClearModSubscriptionCacheDesc)];
    public string U_ResetLauncherDesc => this[nameof(U_ResetLauncherDesc)];
    public string U_MultiplayerSyncDiagnosticsDesc => this[nameof(U_MultiplayerSyncDiagnosticsDesc)];
    public string U_ClearAllCacheDesc => this[nameof(U_ClearAllCacheDesc)];
    public string U_RestoreDesc => this[nameof(U_RestoreDesc)];
    public string C_PageSubtitle => this[nameof(C_PageSubtitle)];
    public string C_PathPlaceholder => this[nameof(C_PathPlaceholder)];
    public string C_ComingSoonTitle => this[nameof(C_ComingSoonTitle)];
    public string C_ComingSoonDesc => this[nameof(C_ComingSoonDesc)];
    public string C_EnableEnvMapsDesc => this[nameof(C_EnableEnvMapsDesc)];
    public string C_BackupWarning => this[nameof(C_BackupWarning)];
    public string C_ClearConsole => this[nameof(C_ClearConsole)];

    public event PropertyChangedEventHandler? PropertyChanged;

    public void SetCulture(CultureInfo culture)
    {
        var selected = culture.TwoLetterISOLanguageName == "zh"
            ? CultureInfo.GetCultureInfo("zh-CN")
            : CultureInfo.GetCultureInfo("en-US");
        if (Culture.Name == selected.Name && i18n.Culture?.Name == selected.Name) return;

        Culture = selected;
        i18n.Culture = selected;
        foreach (var name in ResourcePropertyNames)
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
