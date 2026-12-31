using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace CineOPS.Baksi.Core
{
    public class LoadedFileItem
    {
        public string Id { get; set; }
        public string FilePath { get; set; }
        public string FileName { get; set; }
        public string Kind { get; set; } // "CPL", "KDM", "PEM", "OTHER"
        public long SizeBytes { get; set; }
        public string SizeHuman { get; set; }
        public string MetaSummary { get; set; }
        public string StatusText { get; set; }
        public bool Valid { get; set; }
    }

    public class MediablockInfo
    {
        public string Manufacturer { get; set; } = "Bilinmiyor";
        public string ModelLabel { get; set; } = "-";
        public string EntityFull { get; set; } = "-";
        public string SerialDisplay { get; set; } = "-";
        public string DeviceDnQualifier { get; set; } = "-";
        public string IssuerDnQualifier { get; set; } = "-";
        public string IssuerCaLabel { get; set; } = "";
    }

    public class CplAnalysisItem
    {
        public string FilePath { get; set; }
        public string FileName { get; set; }
        public string CplId { get; set; }
        public string ContentTitle { get; set; }
        public string ContentKind { get; set; }
        public string Standard { get; set; } // "SMPTE" or "Interop"
        public string PackageType { get; set; } = "OV"; // "OV" or "VF"
        public int ExternalAssetCount { get; set; }
        public bool Encrypted { get; set; }
        public bool Signed { get; set; }
        public double FrameRate { get; set; }
        public string FrameRateText { get; set; }
        public string ResolutionText { get; set; }
        public string AspectText { get; set; }
        public string SoundText { get; set; }
        public string SubtitleText { get; set; }
        public string DurationText { get; set; }
        public int ReelCount { get; set; }
        public long TotalFrames { get; set; }
        public List<string> RequiredKeyIds { get; set; } = new List<string>();
        public List<string> AllReelAssetIds { get; set; } = new List<string>();
        public List<string> OwnPackageAssetIds { get; set; } = new List<string>();
        public List<string> ExternalReelAssetIds { get; set; } = new List<string>();
        public string SourcePackagePath { get; set; } = "";
        public bool IsStandaloneCplFile { get; set; }
        public int MatchedKdmCount { get; set; }
        public string OvLinkState { get; set; } = "none"; // "none", "matched", "mismatch", "needs_ov"
        public string OvLinkNote { get; set; } = "";
        public List<string> Warnings { get; set; } = new List<string>();
    }

    public class DcpPillarStatus
    {
        public string Name { get; set; } = ""; // "ASSETMAP", "VOLINDEX", "PKL", "CPL"
        public string State { get; set; } = "error"; // "ok", "warn", "error"
        public bool Present { get; set; }
        public bool Valid { get; set; }
        public string FileName { get; set; } = "-";
        public string BadgeText { get; set; } = "";
        public string SummaryText { get; set; } = "";
    }

    public class DcpPackageQuickCheckItem
    {
        public string PackageId { get; set; } = "";
        public string PackagePath { get; set; } = "";
        public string FolderName { get; set; } = "";
        public bool IsZipArchive { get; set; }
        public string Standard { get; set; } = "-"; // "SMPTE", "Interop", or "-"
        public string PackageType { get; set; } = "OV"; // "OV" or "VF"
        public bool Valid { get; set; }
        public bool HasWarnings { get; set; }
        public int ErrorCount { get; set; }
        public int WarningCount { get; set; }
        public string StatusBadgeText { get; set; } = "";
        public DcpPillarStatus AssetMap { get; set; } = new DcpPillarStatus { Name = "ASSETMAP" };
        public DcpPillarStatus VolIndex { get; set; } = new DcpPillarStatus { Name = "VOLINDEX" };
        public DcpPillarStatus Pkl { get; set; } = new DcpPillarStatus { Name = "PKL" };
        public DcpPillarStatus Cpl { get; set; } = new DcpPillarStatus { Name = "CPL" };
        public List<string> Errors { get; set; } = new List<string>();
        public List<string> Warnings { get; set; } = new List<string>();
    }

    public class KdmAnalysisItem
    {
        public string FilePath { get; set; }
        public string FileName { get; set; }
        public string Standard { get; set; }
        public string TargetCplId { get; set; }
        public string ContentTitle { get; set; }
        public string StartLocalText { get; set; }
        public string EndLocalText { get; set; }
        public string WindowCompactText { get; set; }
        public string ValidityState { get; set; } // "active", "future", "expired", "unknown"
        public string ValidityBadgeText { get; set; }
        public bool Signed { get; set; }
        public int KeyCount { get; set; }
        public string KeySummary { get; set; }
        public MediablockInfo Mediablock { get; set; } = new MediablockInfo();
        public List<string> KeyIds { get; set; } = new List<string>();

        // Cross-compatibility flags populated when CPL and/or PEM (or Saved Screen Vault) are also present
        public string CplMatchState { get; set; } = "none"; // "none", "matched", "missing_keys", "mismatch"
        public string CplMatchNote { get; set; } = "";
        public string MatchedCplPackageType { get; set; } = ""; // "OV", "VF", or ""
        public string MatchedCplTitle { get; set; } = "";
        public string PemMatchState { get; set; } = "none"; // "none", "matched", "mismatch"
        public string PemMatchNote { get; set; } = "";
        public string PemMatchSource { get; set; } = "none"; // "none", "loaded", "vault"
        public string MatchedCinemaId { get; set; } = "";
        public string MatchedCinemaName { get; set; } = "";
        public string MatchedScreenId { get; set; } = "";
        public string MatchedScreenName { get; set; } = "";
        public string MatchedScreenShortName { get; set; } = "";
        public int MatchedScreenSortOrder { get; set; } = 999;
    }

    public class PemAnalysisItem
    {
        public string FilePath { get; set; }
        public string FileName { get; set; }
        public int ChainCount { get; set; }
        public bool IsPemText { get; set; }
        public bool IsSha256 { get; set; }
        public bool IsSecurityManagerRole { get; set; } = true;
        public bool IsAuxiliaryNonKdmRole { get; set; }
        public string NotBeforeText { get; set; }
        public string NotAfterText { get; set; }
        public int ExpiryYear { get; set; }
        public string ValidityState { get; set; } // "valid", "expired", "future"
        public string ValidityBadgeText { get; set; }
        public MediablockInfo Mediablock { get; set; } = new MediablockInfo();
        public string MatchedCinemaId { get; set; } = "";
        public string MatchedCinemaName { get; set; } = "";
        public string MatchedScreenId { get; set; } = "";
        public string MatchedScreenName { get; set; } = "";
    }

    public class CompatibilitySummary
    {
        public bool Visible { get; set; }
        public string Level { get; set; } = "info"; // "ok", "warn", "error", "info"
        public string Headline { get; set; } = "";
        public string DcpPkgPillText { get; set; } = "";
        public string DcpPkgState { get; set; } = "none"; // "ok", "warn", "error", "none"
        public string OvVfPillText { get; set; } = "";
        public string OvVfState { get; set; } = "none"; // "ok", "warn", "error", "none"
        public string CplKdmPillText { get; set; } = "";
        public string CplKdmState { get; set; } = "none"; // "ok", "warn", "error", "none"
        public string KdmPemPillText { get; set; } = "";
        public string KdmPemState { get; set; } = "none"; // "ok", "warn", "error", "none"
        public List<string> Details { get; set; } = new List<string>();
    }

    public class SimpleAnalysisResponse
    {
        public List<LoadedFileItem> Files { get; set; } = new List<LoadedFileItem>();
        public List<DcpPackageQuickCheckItem> Packages { get; set; } = new List<DcpPackageQuickCheckItem>();
        public string TotalSummaryText { get; set; } = "Henüz dosya eklenmedi";
        public string BottomStatusText { get; set; } = "CPL, KDM veya .PEM dosyalarınızı sürükleyip bırakın";
        public CompatibilitySummary Compatibility { get; set; } = new CompatibilitySummary();
        public List<CplAnalysisItem> Cpls { get; set; } = new List<CplAnalysisItem>();
        public List<KdmAnalysisItem> Kdms { get; set; } = new List<KdmAnalysisItem>();
        public List<PemAnalysisItem> Pems { get; set; } = new List<PemAnalysisItem>();
        public int VaultCinemaCount { get; set; }
        public int VaultScreenCount { get; set; }
        public int UnmatchedKdmCount { get; set; }
        public string ActiveCinemaId { get; set; } = "ALL";
        public string ActiveCinemaName { get; set; } = "";
        public List<string> MissingVaultScreens { get; set; } = new List<string>();
        public List<CinemaKdmCoverageItem> CinemaCoverages { get; set; } = new List<CinemaKdmCoverageItem>();
        public string AllMissingCopyText { get; set; } = "";
    }

    public class MissingScreenDetailItem
    {
        public string ScreenId { get; set; } = "";
        public string CinemaId { get; set; } = "";
        public string CinemaName { get; set; } = "";
        public string ScreenName { get; set; } = "";
        public string FullDisplayName { get; set; } = "";
        public int SortOrder { get; set; } = 999;
        public string Manufacturer { get; set; } = "";
        public string ModelLabel { get; set; } = "";
        public string SerialDisplay { get; set; } = "";
        public string DeviceDnQualifier { get; set; } = "";
    }

    public class CinemaKdmCoverageItem
    {
        public string CinemaId { get; set; } = "";
        public string CinemaName { get; set; } = "";
        public string KdmEmail { get; set; } = "";
        public int TotalScreens { get; set; }
        public int MatchedScreens { get; set; }
        public int CinemaKdmCount { get; set; }
        public string State { get; set; } = "none"; // "complete", "partial", "none"
        public List<string> MissingScreenNames { get; set; } = new List<string>();
        public List<MissingScreenDetailItem> MissingScreens { get; set; } = new List<MissingScreenDetailItem>();
        public string MissingCopyText { get; set; } = "";
    }

    public class SavedCinemaVaultFile
    {
        public string Schema { get; set; } = "cineops.baksi.chain";
        public int SchemaVersion { get; set; } = 2;
        public string ActiveCinemaId { get; set; } = "ALL";
        public string ExportedAt { get; set; } = "";
        public List<SavedCinemaGroup> Cinemas { get; set; } = new List<SavedCinemaGroup>();
    }

    public class SavedCinemaGroup
    {
        public string Id { get; set; } = "";
        public string CinemaName { get; set; } = "";
        public bool IsDefaultCinema { get; set; }
        public string City { get; set; } = "";
        public string KdmEmail { get; set; } = "";
        public string SecondaryEmail { get; set; } = "";
        public string ContactPerson { get; set; } = "";
        public string ContactPhone { get; set; } = "";
        public string SourceTag { get; set; } = ""; // "MERKUT" or ""
        public string UpdatedAtText { get; set; } = "";
        public List<SavedScreenPemEntry> Screens { get; set; } = new List<SavedScreenPemEntry>();
    }

    public class SavedScreenPemEntry
    {
        public string Id { get; set; } = "";
        public string CinemaId { get; set; } = "";
        public string ScreenName { get; set; } = "";
        public string OriginalFileName { get; set; } = "";
        public string RawCertBase64 { get; set; } = "";
        public string AddedAtText { get; set; } = "";
        public string SeatCount { get; set; } = "";
        public string ScreenFormat { get; set; } = "";
        public string SoundFormat { get; set; } = "";
        public string ProjectorSummary { get; set; } = "";
        public string ProjectorSerial { get; set; } = "";
    }

    public class SavedCinemaGroupView
    {
        public string Id { get; set; } = "";
        public string CinemaName { get; set; } = "";
        public bool IsDefaultCinema { get; set; }
        public string City { get; set; } = "";
        public string KdmEmail { get; set; } = "";
        public string ContactPerson { get; set; } = "";
        public string ContactPhone { get; set; } = "";
        public string SourceTag { get; set; } = "";
        public string UpdatedAtText { get; set; } = "";
        public int ScreenCount { get; set; }
    }

    public class SavedScreenPemView
    {
        public string Id { get; set; } = "";
        public string CinemaId { get; set; } = "";
        public string CinemaName { get; set; } = "";
        public string ScreenName { get; set; } = "";
        public string FullDisplayName { get; set; } = "";
        public int SortOrder { get; set; } = 999;
        public string OriginalFileName { get; set; } = "";
        public string AddedAtText { get; set; } = "";
        public string SeatCount { get; set; } = "";
        public string ScreenFormat { get; set; } = "";
        public string SoundFormat { get; set; } = "";
        public string ProjectorSummary { get; set; } = "";
        public string KdmEmail { get; set; } = "";
        public string SourceTag { get; set; } = "";
        public int ChainCount { get; set; }
        public string NotBeforeText { get; set; } = "";
        public string NotAfterText { get; set; } = "";
        public int ExpiryYear { get; set; }
        public string ValidityState { get; set; } = "valid";
        public string ValidityBadgeText { get; set; } = "";
        public MediablockInfo Mediablock { get; set; } = new MediablockInfo();
    }

    public class VaultDeviceConflictItem
    {
        public string ConflictId { get; set; } = "";
        public string ExistingCinemaId { get; set; } = "";
        public string ExistingCinemaName { get; set; } = "";
        public string ExistingScreenId { get; set; } = "";
        public string ExistingScreenName { get; set; } = "";
        public string TargetCinemaId { get; set; } = "";
        public string TargetCinemaName { get; set; } = "";
        public string TargetScreenId { get; set; } = "";
        public string TargetScreenName { get; set; } = "";
        public string TargetExistingSerial { get; set; } = "";
        public string TargetExistingBrandModel { get; set; } = "";
        public string SuggestedNewScreenName { get; set; } = "";
        public string IncomingFileName { get; set; } = "";
        public string IncomingRawCertBase64 { get; set; } = "";
        public MediablockInfo IncomingMediablock { get; set; } = new MediablockInfo();
    }

    public class ScreenVaultResponse
    {
        public string ActiveCinemaId { get; set; } = "ALL";
        public int TotalCinemaCount { get; set; }
        public int TotalScreenCount { get; set; }
        public List<SavedCinemaGroupView> Cinemas { get; set; } = new List<SavedCinemaGroupView>();
        public List<SavedScreenPemView> Screens { get; set; } = new List<SavedScreenPemView>();
        public List<SavedScreenPemView> AllScreens { get; set; } = new List<SavedScreenPemView>();
        public List<VaultDeviceConflictItem> Conflicts { get; set; } = new List<VaultDeviceConflictItem>();
        public string SummaryText { get; set; } = "";
    }

    public class SpeedTestResult
    {
        public bool Ok { get; set; }
        public string Error { get; set; }
        public string FolderName { get; set; }
        public string SampleFileName { get; set; }
        public long TotalPackageBytes { get; set; }
        public string TotalPackageHuman { get; set; }
        public int FileCount { get; set; }
        public long SampledBytes { get; set; }
        public double ReadSpeedMBps { get; set; }
        public string ConnectionHint { get; set; }
        public bool IsSlowBottleneck { get; set; }
        public double EstimatedFullSeconds { get; set; }
        public string EstimatedFullText { get; set; }
        public string EstimatedRangeText { get; set; }
        public string FastModeRangeText { get; set; } = "Ortalama  2 – 5 saniye";
    }

    public class DeepIssueItem
    {
        public string Id { get; set; }
        public string Severity { get; set; } // "ERROR", "WARNING"
        public string Code { get; set; }
        public string Title { get; set; }
        public string Message { get; set; }
        public string Asset { get; set; }
        public string CurrentValue { get; set; }
        public string ExpectedValue { get; set; }
        public string PlayabilityNote { get; set; }
        public bool BlocksPlayback { get; set; }
    }

    public class DeepPassedItem
    {
        public string Code { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public string Asset { get; set; }
        public double ElapsedSeconds { get; set; }
    }

    public class DeepAssetRow
    {
        public string Id { get; set; }
        public string FileName { get; set; }
        public string Kind { get; set; } // "Görüntü MXF", "Ses MXF", "Altyazı", "CPL", "PKL", "ASSETMAP"
        public long SizeBytes { get; set; }
        public string SizeHuman { get; set; }
        public string Details { get; set; }
        public string HashStatus { get; set; } // "Doğrulandı", "Atlandı", "Hatalı", "Dış OV"
        public string SourcePackage { get; set; } = "DCP"; // "OV", "VF", or "DCP"
        public bool Ok { get; set; }
    }

    public class DcpFolderProbeResult
    {
        public bool Ok { get; set; }
        public string Path { get; set; } = "";
        public string FolderName { get; set; } = "";
        public bool HasAssetMap { get; set; }
        public string Standard { get; set; } = "SMPTE";
        public string PackageType { get; set; } = "OV"; // "OV" or "VF"
        public int CplCount { get; set; }
        public int ExternalRefCount { get; set; }
        public string CplTitle { get; set; } = "";
        public string SuggestedOvPath { get; set; } = "";
        public string SuggestedOvFolderName { get; set; } = "";
    }

    public class DeepCheckResult
    {
        public bool Ok { get; set; }
        public bool Cancelled { get; set; }
        public string Error { get; set; }
        public string CheckedAt { get; set; }
        public string DcpPath { get; set; }
        public string OvPath { get; set; }
        public string OvFolderName { get; set; } = "";
        public int ExternalOvAssetCount { get; set; }
        public string KdmPath { get; set; }
        public string FolderName { get; set; }
        public bool HashVerified { get; set; }
        public bool Valid { get; set; }
        public string Standard { get; set; } // "SMPTE" or "Interop"
        public string PackageType { get; set; } // "OV" or "VF"
        public long TotalBytes { get; set; }
        public string TotalSizeHuman { get; set; }
        public int FileCount { get; set; }
        public int TotalChecks { get; set; }
        public int PassedCount { get; set; }
        public int ErrorCount { get; set; }
        public int WarningCount { get; set; }
        public double DurationSeconds { get; set; }
        public double AverageSpeedMBps { get; set; }
        public List<CplAnalysisItem> Cpls { get; set; } = new List<CplAnalysisItem>();
        public KdmAnalysisItem KdmInfo { get; set; }
        public List<DeepIssueItem> Issues { get; set; } = new List<DeepIssueItem>();
        public List<DeepPassedItem> PassedChecks { get; set; } = new List<DeepPassedItem>();
        public List<DeepAssetRow> Assets { get; set; } = new List<DeepAssetRow>();
        public string Language { get; set; } = "tr";

        [JsonIgnore]
        public Dictionary<string, DeepCheckResult> LocalizedVariants { get; set; }

        public DeepCheckResult ForLanguage(string lang)
        {
            string norm = Loc.Normalize(lang);
            if (LocalizedVariants != null && LocalizedVariants.TryGetValue(norm, out DeepCheckResult hit) && hit != null)
                return hit;
            return this;
        }
    }

    public class ReportOptions
    {
        public string CustomTitle { get; set; }
        public string Format { get; set; } = "PDF"; // "PDF" or "TXT"
        public string Language { get; set; } = "tr"; // "tr" or "en"
        public bool IncludeCplSummary { get; set; } = true;
        public bool IncludeCompatibility { get; set; } = true;
        public bool IncludeDeepIssues { get; set; } = true;
        public bool IncludePassedChecks { get; set; } = false;
    }

    public class ReportPreviewResponse
    {
        public string SuggestedTitle { get; set; }
        public string EffectiveTitle { get; set; }
        public string HtmlPreview { get; set; }
        public string PlainText { get; set; }
        public bool HasAnyData { get; set; }
    }

    public class UpdateCheckResponse
    {
        public string State { get; set; } // "up_to_date", "update_available", "offline"
        public string CurrentVersion { get; set; }
        public string LatestVersion { get; set; }
        public string ReleaseUrl { get; set; }
        public string Message { get; set; }
    }
}
