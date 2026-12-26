

        var todler = new JwtSecurityTokenHandler();
        var t= tokenHandler.CreateToken(tokenDescriptor);
        var tokenString = tokenHandler.WriteToken(token);

        return (tokenString, expiration);
    }
}

                                     
