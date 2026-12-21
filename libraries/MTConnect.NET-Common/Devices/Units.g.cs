// Copyright (c) 2024 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

namespace MTConnect.Devices
{
    /// <summary>
    /// Units string constants as defined by the MTConnect Standard.
    /// </summary>
    public static partial class Units
    {
        /// <summary>
        /// Electric current in ampere.
        /// </summary>
        public const string AMPERE = "AMPERE";
        
        /// <summary>
        /// Temperature in degree Celsius.
        /// </summary>
        public const string CELSIUS = "CELSIUS";
        
        /// <summary>
        /// Electric charge in coulomb.
        /// </summary>
        public const string COULOMB = "COULOMB";
        
        /// <summary>
        /// Count of something.
        /// </summary>
        public const string COUNT = "COUNT";
        
        /// <summary>
        /// Frequency in count per second.
        /// </summary>
        public const string COUNT_PER_SECOND = "COUNT/SECOND";
        
        /// <summary>
        /// Geometric volume in meter.
        /// </summary>
        public const string CUBIC_METER = "CUBIC_METER";
        
        /// <summary>
        /// Geometric volume in millimeter.
        /// </summary>
        public const string CUBIC_MILLIMETER = "CUBIC_MILLIMETER";
        
        /// <summary>
        /// Change of geometric volume per second.
        /// </summary>
        public const string CUBIC_MILLIMETER_PER_SECOND = "CUBIC_MILLIMETER/SECOND";
        
        /// <summary>
        /// Change in geometric volume per second squared.
        /// </summary>
        public const string CUBIC_MILLIMETER_PER_SECOND_SQUARED = "CUBIC_MILLIMETER/SECOND^2";
        
        /// <summary>
        /// Sound level in decibel.
        /// </summary>
        public const string DECIBEL = "DECIBEL";
        
        /// <summary>
        /// Angle in degree.
        /// </summary>
        public const string DEGREE = "DEGREE";
        
        /// <summary>
        /// Space-delimited, floating-point representation of the angular rotation in degrees around the X, Y, and Z axes relative to a cartesian coordinate system respectively in order as A, B, and C. If any of the rotations is not known, it **MUST** be zero (0).
        /// </summary>
        public const string DEGREE_3D = "DEGREE_3D";
        
        /// <summary>
        /// Angular velocity in degree per second.
        /// </summary>
        public const string DEGREE_PER_SECOND = "DEGREE/SECOND";
        
        /// <summary>
        /// Angular acceleration in degree per second squared.
        /// </summary>
        public const string DEGREE_PER_SECOND_SQUARED = "DEGREE/SECOND^2";
        
        /// <summary>
        /// Mass in gram.
        /// </summary>
        public const string GRAM = "GRAM";
        
        /// <summary>
        /// Density in gram per cubic meter.
        /// </summary>
        public const string GRAM_PER_CUBIC_METER = "GRAM/CUBIC_METER";
        
        /// <summary>
        /// Frequency in cycles per second.
        /// </summary>
        public const string HERTZ = "HERTZ";
        
        /// <summary>
        /// Energy in joule.
        /// </summary>
        public const string JOULE = "JOULE";
        
        /// <summary>
        /// Mass in kilogram.
        /// </summary>
        public const string KILOGRAM = "KILOGRAM";
        
        /// <summary>
        /// Volume in liter.
        /// </summary>
        public const string LITER = "LITER";
        
        /// <summary>
        /// Volumetric flow in liter per second.
        /// </summary>
        public const string LITER_PER_SECOND = "LITER/SECOND";
        
        /// <summary>
        /// Length in meter
        /// </summary>
        public const string METER = "METER";
        
        /// <summary>
        /// Acceleration in meter per second squared.
        /// </summary>
        public const string METER_PER_SECOND_SQUARED = "METER/SECOND^2";
        
        /// <summary>
        /// Tilt in micro radian.
        /// </summary>
        public const string MICRO_RADIAN = "MICRO_RADIAN";
        
        /// <summary>
        /// Mass in milligram.
        /// </summary>
        public const string MILLIGRAM = "MILLIGRAM";
        
        /// <summary>
        /// Density in milligram per cubic millimeter.
        /// </summary>
        public const string MILLIGRAM_PER_CUBIC_MILLIMETER = "MILLIGRAM/CUBIC_MILLIMETER";
        
        /// <summary>
        /// Concentration of a dissolved substance in milligram per liter
        /// </summary>
        public const string MILLIGRAM_PER_LITER = "MILLIGRAM/LITER";
        
        /// <summary>
        /// Volume in milliliter.
        /// </summary>
        public const string MILLILITER = "MILLILITER";
        
        /// <summary>
        /// Length in millimeter.
        /// </summary>
        public const string MILLIMETER = "MILLIMETER";
        
        /// <summary>
        /// Point in space identified by X, Y, and Z positions and represented by a space-delimited set of numbers each expressed in millimeters.
        /// </summary>
        public const string MILLIMETER_3D = "MILLIMETER_3D";
        
        /// <summary>
        /// Feedrate per revolution in millimeter per revolution.
        /// </summary>
        public const string MILLIMETER_PER_REVOLUTION = "MILLIMETER/REVOLUTION";
        
        /// <summary>
        /// Speed in millimeter per second.
        /// </summary>
        public const string MILLIMETER_PER_SECOND = "MILLIMETER/SECOND";
        
        /// <summary>
        /// Acceleration in millimeter per second squared.
        /// </summary>
        public const string MILLIMETER_PER_SECOND_SQUARED = "MILLIMETER/SECOND^2";
        
        /// <summary>
        /// Force in newton.
        /// </summary>
        public const string NEWTON = "NEWTON";
        
        /// <summary>
        /// Torque in newton-meter.
        /// </summary>
        public const string NEWTON_METER = "NEWTON_METER";
        
        /// <summary>
        /// Electrical resistance in ohm.
        /// </summary>
        public const string OHM = "OHM";
        
        /// <summary>
        /// Resistivity in ohm-meter.
        /// </summary>
        public const string OHM_METER = "OHM_METER";
        
        /// <summary>
        /// Pressure or stress in pascal.
        /// </summary>
        public const string PASCAL = "PASCAL";
        
        /// <summary>
        /// Viscosity in pascal-second.
        /// </summary>
        public const string PASCAL_SECOND = "PASCAL_SECOND";
        
        /// <summary>
        /// Pressurization rate in pascal per second.
        /// </summary>
        public const string PASCAL_PER_SECOND = "PASCAL/SECOND";
        
        /// <summary>
        /// Amount in or for every hundred.
        /// </summary>
        public const string PERCENT = "PERCENT";
        
        /// <summary>
        /// Acidity or alkalinity of a solution in pH.
        /// </summary>
        public const string PH = "PH";
        
        /// <summary>
        /// Rotational velocity in revolution per minute.
        /// </summary>
        public const string REVOLUTION_PER_MINUTE = "REVOLUTION/MINUTE";
        
        /// <summary>
        /// Rotational velocity in revolution per second.
        /// </summary>
        public const string REVOLUTION_PER_SECOND = "REVOLUTION/SECOND";
        
        /// <summary>
        /// Rotational acceleration in revolution per second squared.
        /// </summary>
        public const string REVOLUTION_PER_SECOND_SQUARED = "REVOLUTION/SECOND^2";
        
        /// <summary>
        /// Time in second.
        /// </summary>
        public const string SECOND = "SECOND";
        
        /// <summary>
        /// Electrical conductivity in siemens per meter.
        /// </summary>
        public const string SIEMENS_PER_METER = "SIEMENS/METER";
        
        /// <summary>
        /// Geometric area in millimeter.
        /// </summary>
        public const string SQUARE_MILLIMETER = "SQUARE_MILLIMETER";
        
        /// <summary>
        /// 3D Unit Vector.Space delimited list of three floating point numbers.
        /// </summary>
        public const string UNIT_VECTOR_3D = "UNIT_VECTOR_3D";
        
        /// <summary>
        /// Electric potential, electric potential difference or electromotive force in volt.
        /// </summary>
        public const string VOLT = "VOLT";
        
        /// <summary>
        /// Apparent power in an electrical circuit, equal to the product of root-mean-square (RMS) voltage and RMS current (commonly referred to as VA) in volt-ampere.
        /// </summary>
        public const string VOLT_AMPERE = "VOLT_AMPERE";
        
        /// <summary>
        /// Reactive power in an AC electrical circuit (commonly referred to as VAR) in volt-ampere-reactive.
        /// </summary>
        public const string VOLT_AMPERE_REACTIVE = "VOLT_AMPERE_REACTIVE";
        
        /// <summary>
        /// Power in watt.
        /// </summary>
        public const string WATT = "WATT";
        
        /// <summary>
        /// Electrical energy in watt-second
        /// </summary>
        public const string WATT_SECOND = "WATT_SECOND";
    }
}