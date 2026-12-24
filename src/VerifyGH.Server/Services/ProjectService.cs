
        r
    public async Task<(ProjectDto? project, string? error)> Re
        va
            .Include(p             V            return (n "Invalid review status. Allo
        project.Status           = dto
        p
        project.VerifiedAt       = DateTime

        await _context.SaveChangesAsync();
        return (MapToDto(project), null);
    }
}
