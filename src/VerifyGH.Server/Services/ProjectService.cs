

        return p
    public async Task<(ProjectDto? project, string? error)> Re
        va
            .Include(p             V            return (null, "Invalid review status. Allowed values: Appro
        project.Status           = dto.Status;
        projec
        project.VerifiedAt       = DateTime.UtcNow;

        await _context.SaveChangesAsync();
        return (MapToDto(project), null);
    }
}
