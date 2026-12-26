ic  =     var issuer = jwtSettings["Issuer"] ?? = "] ?? nutes = int.TryParngs["Expi        
        {
            cla.A
        // reachrole
            ny(c => c.Ty
        dd(new Clai
        varion = DateTim.UtcNow.AddMinutes(expiryMinute        {
            Subject = new ClaimsIdentity(claims),
            Expires = expiration,
            Issuer = issuer,
            Audience = audience,
            SigningCredentials = creds
        };

        var tokenHandler = new JwtSecurityTokenHandler();
        var token = tokenHandler.CreateToken(tokenDescriptor);
        var tokenString = tokenHandler.WriteToken(token);

        return (tokenString, expiration);
    }
}

                                     
