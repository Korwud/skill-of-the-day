namespace VacancyService.Domain.Models;

public sealed record ResolvedVacancySkill(long Id, string Code, string Category);
public sealed record ResolvedKeySkills(long CatalogVersion, bool StructureRecognized, string[] Required,
    string[] Issues, string[] UnrecognizedTerms, string ClassifierVersion);
public sealed record ResolvedVacancySkills(ResolvedVacancySkill[] Skills, ResolvedKeySkills? Classification = null);
