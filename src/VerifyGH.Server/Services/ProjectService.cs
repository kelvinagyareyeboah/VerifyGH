// ============================================================================
//  VerifyGH.Server - Services/ProjectService.cs
//  Handles project submissions, lecturer verification, and DTO mapping.
// ============================================================================

#region Using Directives

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

using VerifyGH.Server.Data;
using VerifyGH.Server.Models;
using VerifyGH.Shared.DTOs;
using VerifyGH.Shared.Enums;

#endregion

namespace VerifyGH.Server.Services;

/// <summary>
/// Implements project-related business logic: listing, creating, editing,
/// deleting, and reviewing student project submissions.
/// </summary>
public class ProjectService : IProjectService
{
    #region Constants

    /// <summary>Character used to separate skills in the stored tag string.</summary>
    private const char SkillSeparator = '|';

    // Known lecturer email addresses used when resolving a supervisor by name hint.
    private const string WiafeEmailPrimary   = "iwiafe@ug.edu.gh";
    private const string WiafeEmailSecondary = "wiafe@ug.edu.gh";
    private const string SoliEmail           = "msoli@ug.edu.gh";
    private const string OwusuEmail          = "eowusu@ug.edu.gh";
    private const string AbdulaiEmail        = "jabdulai@ug.edu.gh";
    private const string OkaeEmail           = "pokae@ug.edu.gh";

    /// <summary>Email of the account that is also allowed to delete any submission.</summary>
    private const string SuperDeleterEmail = "onlykelvin06@gmail.com";

    #endregion

    #region Fields

    private readonly ApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;

    #endregion

    #region Constructor

    /// <summary>
    /// Creates the service with its required dependencies.
    /// </summary>
    /// <param name="context">Database context used to read and write projects.</param>
    /// <param name="userManager">Identity user manager used to look up users.</param>
    public ProjectService(
        ApplicationDbContext context,
        UserManager<ApplicationUser> userManager)
    {
        _context = context;
        _userManager = userManager;
    }

    #endregion

    // ── Helpers ──────────────────────────────────────────────────────────────

    #region Helpers

    /// <summary>
    /// Converts the stored skills string (for example "C#|SQL") into a list.
    /// Returns an empty list when the string is null, empty, or whitespace.
    /// </summary>
    private static List<string> SplitSkills(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return new List<string>();
        }

        var parts = raw.Split(SkillSeparator, StringSplitOptions.RemoveEmptyEntries);

        return parts.ToList();
    }

    /// <summary>
    /// Converts a list of skills into the stored string format.
    /// Each skill is trimmed and empty entries are dropped.
    /// </summary>
    private static string JoinSkills(List<string> skills)
    {
        var cleanedSkills = skills
            .Select(s => s.Trim())
            .Where(s => !string.IsNullOrEmpty(s));

        return string.Join(SkillSeparator, cleanedSkills);
    }

    /// <summary>
    /// Maps a <see cref="Project"/> entity to its <see cref="ProjectDto"/>.
    /// Navigation properties (Student, SupervisorLecturer) should be loaded first.
    /// </summary>
    private static ProjectDto MapToDto(Project p) => new()
    {
        // ----- Basic details -----
        Id               = p.Id,
        Title            = p.Title,
        Description      = p.Description,
        RepositoryUrl    = p.RepositoryUrl,
        LiveDemoUrl      = p.LiveDemoUrl,
        DocumentUrl      = p.DocumentUrl,
        CreatedAt        = p.CreatedAt,

        // ----- Student details -----
        StudentId        = p.StudentUserId,
        StudentName      = p.Student?.FullName ?? string.Empty,
        Institution      = p.Student?.Institution,

        // ----- Verification details -----
        Status               = p.Status,
        SupervisorLecturerId = p.SupervisorLecturerId,
        SupervisorName       = p.SupervisorLecturer?.FullName,
        LecturerFeedback     = p.LecturerFeedback,
        VerifiedAt           = p.VerifiedAt,

        // ----- Skills -----
        Skills           = SplitSkills(p.SkillsTags)
    };

    #endregion

    // ── GET /api/projects ─────────────────────────────────────────────────────

    #region GetProjectsAsync

    /// <summary>
    /// Returns all projects, newest first, optionally filtered by status and skill.
    /// </summary>
    /// <param name="status">Optional status name (case-insensitive).</param>
    /// <param name="skill">Optional skill text to search for in the skills tags.</param>
    public async Task<List<ProjectDto>> GetProjectsAsync(string? status, string? skill)
    {
        // Start with all projects, including the related student and supervisor.
        var query = _context.Projects
            .Include(p => p.Student)
            .Include(p => p.SupervisorLecturer)
            .AsQueryable();

        // Filter by status, but only when the text is a valid status name.
        var hasStatusFilter = !string.IsNullOrWhiteSpace(status);

        if (hasStatusFilter &&
            Enum.TryParse<VerificationStatus>(status, ignoreCase: true, out var parsedStatus))
        {
            query = query.Where(p => p.Status == parsedStatus);
        }

        // Filter by skill using a substring match on the tags string.
        if (!string.IsNullOrWhiteSpace(skill))
        {
            query = query.Where(p => p.SkillsTags.Contains(skill));
        }

        // Newest submissions first.
        var projects = await query
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync();

        return projects.Select(MapToDto).ToList();
    }

    #endregion

    // ── GET /api/projects/{id} ────────────────────────────────────────────────

    #region GetProjectByIdAsync

    /// <summary>
    /// Returns a single project by ID, or null when it does not exist.
    /// </summary>
    public async Task<ProjectDto?> GetProjectByIdAsync(int id)
    {
        var project = await _context.Projects
            .Include(p => p.Student)
            .Include(p => p.SupervisorLecturer)
            .FirstOrDefaultAsync(p => p.Id == id);

        if (project is null)
        {
            return null;
        }

        return MapToDto(project);
    }

    #endregion

    // ── POST /api/projects ────────────────────────────────────────────────────

    #region CreateProjectAsync

    /// <summary>
    /// Creates a new project for a student, resolving the supervisor if one was given.
    /// New projects always start with <see cref="VerificationStatus.Pending"/>.
    /// </summary>
    public async Task<(ProjectDto? project, string? error)> CreateProjectAsync(
        CreateProjectDto dto, string studentUserId)
    {
        // ----- Step 1: resolve the supervisor from the text the student entered -----
        string? resolvedSupervisorId = null;

        if (!string.IsNullOrWhiteSpace(dto.SupervisorLecturerId))
        {
            var raw = dto.SupervisorLecturerId.Trim();

            // First try the text as a user ID, then as an email address.
            var supervisor = await _userManager.FindByIdAsync(raw)
                          ?? await _userManager.FindByEmailAsync(raw);

            // If nothing matched, try to guess the lecturer from a name hint.
            if (supervisor is null && raw.Contains("wiafe", StringComparison.OrdinalIgnoreCase))
            {
                supervisor = await _userManager.FindByEmailAsync(WiafeEmailPrimary)
                          ?? await _userManager.FindByEmailAsync(WiafeEmailSecondary);
            }

            if (supervisor is null && raw.Contains("soli", StringComparison.OrdinalIgnoreCase))
            {
                supervisor = await _userManager.FindByEmailAsync(SoliEmail);
            }

            if (supervisor is null && raw.Contains("owusu", StringComparison.OrdinalIgnoreCase))
            {
                supervisor = await _userManager.FindByEmailAsync(OwusuEmail);
            }

            if (supervisor is null && raw.Contains("abdulai", StringComparison.OrdinalIgnoreCase))
            {
                supervisor = await _userManager.FindByEmailAsync(AbdulaiEmail);
            }

            if (supervisor is null && raw.Contains("okae", StringComparison.OrdinalIgnoreCase))
            {
                supervisor = await _userManager.FindByEmailAsync(OkaeEmail);
            }

            // Use the supervisor only if one was found.
            if (supervisor is not null)
            {
                resolvedSupervisorId = supervisor.Id;
            }
        }

        // ----- Step 2: if no supervisor was entered at all, use the default lecturer -----
        var noSupervisorResolved = resolvedSupervisorId is null;
        var noSupervisorEntered  = string.IsNullOrWhiteSpace(dto.SupervisorLecturerId);

        if (noSupervisorResolved && noSupervisorEntered)
        {
            var defaultLecturer = await _userManager.FindByEmailAsync(SoliEmail);

            if (defaultLecturer is not null)
            {
                resolvedSupervisorId = defaultLecturer.Id;
            }
        }

        // ----- Step 3: build the new project entity -----
        var project = new Project
        {
            Title                = dto.Title,
            Description          = dto.Description,
            RepositoryUrl        = dto.RepositoryUrl,
            LiveDemoUrl          = dto.LiveDemoUrl,
            DocumentUrl          = dto.DocumentUrl,
            SkillsTags           = JoinSkills(dto.Skills),
            SupervisorLecturerId = resolvedSupervisorId,
            StudentUserId        = studentUserId,
            Status               = VerificationStatus.Pending,
            CreatedAt            = DateTime.UtcNow
        };

        // ----- Step 4: save it -----
        _context.Projects.Add(project);
        await _context.SaveChangesAsync();

        // ----- Step 5: reload with navigation properties for the response -----
        var created = await _context.Projects
            .Include(p => p.Student)
            .Include(p => p.SupervisorLecturer)
            .FirstAsync(p => p.Id == project.Id);

        return (MapToDto(created), null);
    }

    #endregion

    // ── PUT /api/projects/{id} ────────────────────────────────────────────────

    #region UpdateProjectAsync

    /// <summary>
    /// Updates a project. Only the owner can edit it, and only while it is still Pending.
    /// </summary>
    public async Task<(ProjectDto? project, string? error)> UpdateProjectAsync(
        int id, CreateProjectDto dto, string requestingUserId)
    {
        var project = await _context.Projects
            .Include(p => p.Student)
            .Include(p => p.SupervisorLecturer)
            .FirstOrDefaultAsync(p => p.Id == id);

        // ----- Validation: the project must exist -----
        if (project is null)
        {
            return (null, "Project not found.");
        }

        // ----- Validation: only the owner may edit -----
        if (project.StudentUserId != requestingUserId)
        {
            return (null, "You are not authorised to edit this submission.");
        }

        // ----- Validation: only Pending submissions can be edited -----
        if (project.Status != VerificationStatus.Pending)
        {
            return (null, "Cannot edit a submission that is under review or has been decided.");
        }

        // ----- Validation: a supplied supervisor must be a real lecturer -----
        if (!string.IsNullOrWhiteSpace(dto.SupervisorLecturerId))
        {
            var supervisor = await _userManager.FindByIdAsync(dto.SupervisorLecturerId);

            if (supervisor is null || supervisor.Role != UserRole.Lecturer)
            {
                return (null, "The specified supervisor lecturer was not found.");
            }
        }

        // ----- Apply the changes -----
        project.Title                = dto.Title;
        project.Description          = dto.Description;
        project.RepositoryUrl        = dto.RepositoryUrl;
        project.LiveDemoUrl          = dto.LiveDemoUrl;
        project.DocumentUrl          = dto.DocumentUrl;
        project.SkillsTags           = JoinSkills(dto.Skills);
        project.SupervisorLecturerId = dto.SupervisorLecturerId;

        await _context.SaveChangesAsync();

        return (MapToDto(project), null);
    }

    #endregion

    // ── DELETE /api/projects/{id} ─────────────────────────────────────────────

    #region DeleteProjectAsync

    /// <summary>
    /// Deletes a project. Allowed for the owner, and for the special account
    /// identified by <see cref="SuperDeleterEmail"/>.
    /// </summary>
    public async Task<(bool success, string? error)> DeleteProjectAsync(
        int id, string requestingUserId)
    {
        var project = await _context.Projects.FindAsync(id);

        // ----- Validation: the project must exist -----
        if (project is null)
        {
            return (false, "Project not found.");
        }

        // ----- Authorisation -----
        // When the project has an owner and the caller is not that owner,
        // only the special account may continue.
        var projectHasOwner = !string.IsNullOrEmpty(project.StudentUserId);
        var callerIsNotOwner = project.StudentUserId != requestingUserId;

        if (projectHasOwner && callerIsNotOwner)
        {
            var superDeleter = await _userManager.FindByEmailAsync(SuperDeleterEmail);

            if (requestingUserId != superDeleter?.Id)
            {
                return (false, "You are not authorised to delete this submission.");
            }
        }

        // ----- Delete and save -----
        _context.Projects.Remove(project);
        await _context.SaveChangesAsync();

        return (true, null);
    }

    #endregion

    // ── GET /api/verification/pending ─────────────────────────────────────────

    #region GetPendingForLecturerAsync

    /// <summary>
    /// Returns projects visible to a lecturer: those assigned to them,
    /// plus those with no supervisor assigned. Newest first.
    /// </summary>
    public async Task<List<ProjectDto>> GetPendingForLecturerAsync(string lecturerUserId)
    {
        var query = _context.Projects
            .Include(p => p.Student)
            .Include(p => p.SupervisorLecturer)
            .AsQueryable();

        // Only filter when a lecturer ID was supplied.
        if (!string.IsNullOrEmpty(lecturerUserId))
        {
            query = query.Where(p =>
                p.SupervisorLecturerId == lecturerUserId ||
                string.IsNullOrEmpty(p.SupervisorLecturerId));
        }

        var projects = await query
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync();

        return projects.Select(MapToDto).ToList();
    }

    #endregion

    // ── POST /api/verification/{id}/review ────────────────────────────────────

    #region ReviewProjectAsync

    /// <summary>
    /// Records a lecturer's review decision (Approved, Rejected, or NeedsRevision).
    /// </summary>
    public async Task<(ProjectDto? project, string? error)> ReviewProjectAsync(
        int id, VerifyProjectDto dto, string lecturerUserId)
    {
        var project = await _context.Projects
            .Include(p => p.Student)
            .Include(p => p.SupervisorLecturer)
            .FirstOrDefaultAsync(p => p.Id == id);

        // ----- Validation: the project must exist -----
        if (project is null)
        {
            return (null, "Project not found.");
        }

        // If the project wasn't explicitly assigned to this lecturer,
        // assign it to them as reviewer.
        if (project.SupervisorLecturerId != lecturerUserId)
        {
            project.SupervisorLecturerId = lecturerUserId;
        }

        // ----- Validation: the decision must be one of the allowed statuses -----
        var allowedStatuses = new[]
        {
            VerificationStatus.Approved,
            VerificationStatus.Rejected,
            VerificationStatus.NeedsRevision
        };

        if (!allowedStatuses.Contains(dto.Status))
        {
            return (null, "Invalid review status. Allowed values: Approved, Rejected, NeedsRevision.");
        }

        // ----- Record the decision -----
        project.Status           = dto.Status;
        project.LecturerFeedback = dto.Feedback;
        project.VerifiedAt       = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        return (MapToDto(project), null);
    }

    #endregion
}
