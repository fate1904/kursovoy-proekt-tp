CREATE TABLE IF NOT EXISTS airport_metadata (
    id TINYINT PRIMARY KEY,
    next_id INT NOT NULL,
    initialized BOOLEAN NOT NULL
) ENGINE=InnoDB;
INSERT IGNORE INTO airport_metadata (id, next_id, initialized) VALUES (1, 1, FALSE);

CREATE TABLE IF NOT EXISTS airports (
    id INT PRIMARY KEY,
    name VARCHAR(150) NOT NULL,
    iata VARCHAR(3) NOT NULL UNIQUE,
    city VARCHAR(150) NOT NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE IF NOT EXISTS airlines (
    id INT PRIMARY KEY,
    name VARCHAR(150) NOT NULL,
    iata VARCHAR(2) NOT NULL UNIQUE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE IF NOT EXISTS airplanes (
    id INT PRIMARY KEY,
    registration VARCHAR(150) NOT NULL UNIQUE,
    model VARCHAR(150) NOT NULL,
    capacity INT NOT NULL,
    airline_id INT NOT NULL,
    FOREIGN KEY (airline_id) REFERENCES airlines(id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE IF NOT EXISTS flights (
    id INT PRIMARY KEY,
    number VARCHAR(150) NOT NULL,
    airline_id INT NOT NULL,
    origin_id INT NOT NULL,
    destination_id INT NOT NULL,
    airplane_id INT NOT NULL,
    departure DATETIME(6) NOT NULL,
    arrival DATETIME(6) NOT NULL,
    status INT NOT NULL,
    FOREIGN KEY (airline_id) REFERENCES airlines(id),
    FOREIGN KEY (origin_id) REFERENCES airports(id),
    FOREIGN KEY (destination_id) REFERENCES airports(id),
    FOREIGN KEY (airplane_id) REFERENCES airplanes(id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE IF NOT EXISTS passengers (
    id INT PRIMARY KEY,
    full_name VARCHAR(150) NOT NULL,
    passport VARCHAR(150) NOT NULL UNIQUE,
    contact VARCHAR(150) NOT NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE IF NOT EXISTS tickets (
    id INT PRIMARY KEY,
    number VARCHAR(32) NOT NULL UNIQUE,
    flight_id INT NOT NULL,
    passenger_id INT NOT NULL,
    seat INT NOT NULL,
    service_class INT NOT NULL,
    status INT NOT NULL,
    FOREIGN KEY (flight_id) REFERENCES flights(id),
    FOREIGN KEY (passenger_id) REFERENCES passengers(id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE IF NOT EXISTS registrations (
    id INT PRIMARY KEY,
    ticket_id INT NOT NULL UNIQUE,
    registered_at DATETIME(6) NOT NULL,
    boarding_pass VARCHAR(32) NOT NULL UNIQUE,
    baggage_weight DECIMAL(20, 10) NOT NULL,
    baggage_count INT NOT NULL,
    baggage_tags JSON NULL,
    FOREIGN KEY (ticket_id) REFERENCES tickets(id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE IF NOT EXISTS maintenance (
    id INT PRIMARY KEY,
    airplane_id INT NOT NULL,
    starts_at DATETIME(6) NOT NULL,
    ends_at DATETIME(6) NOT NULL,
    type VARCHAR(150) NOT NULL,
    status INT NOT NULL,
    FOREIGN KEY (airplane_id) REFERENCES airplanes(id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE IF NOT EXISTS staff_users (
    login VARCHAR(100) PRIMARY KEY,
    name VARCHAR(150) NOT NULL,
    role VARCHAR(50) NOT NULL,
    password_hash VARCHAR(255) NOT NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
