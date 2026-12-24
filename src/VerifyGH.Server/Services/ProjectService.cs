

        return p
    public async Task<(ProjectDto? project, string? error)> Re
        va
            .Include(p => p.
            return (nul
            Verification
        if (!allowedStatuses.Contains(dto.Status))
            return (null, "Invalid review status. Allowed values: Approved, Rejected, NeedsRevision.");

        project.Status           = dto.Status;
        project.LecturerFeedback 
        project.VerifiedAt       = DateTime.UtcNow;

        await _context.SaveChangesAsync();
        return (MapToDto(project), null);
    }
}
