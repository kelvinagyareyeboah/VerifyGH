

        varer = new JwtSecurityTokenHandler();
        var tokenHandler.CreateToken(tokenDescriptor);
        var tokenString = tokenHandler.WriteToken(token);

        return (tokenString, expiration);
    }
}

                                     
